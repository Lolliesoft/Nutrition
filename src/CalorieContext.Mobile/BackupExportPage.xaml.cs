using System.Globalization;
using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BackupExportPage : ContentPage
{
    private readonly DiaryStore diary;
    private bool busy;

    internal BackupExportPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
        Protect.IsToggled = BackupReminders.LastProtected;
        UpdateProtection();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LastBackup.Text = BackupReminders.Status;
    }

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        Password.Text = Confirm.Text = "";
    }

    private void NextPassword(object? sender, EventArgs e) => Confirm.Focus();
    private async void RemindersClicked(object? sender, EventArgs e)
    {
        if (!busy && IsTopPage) await Navigation.PushAsync(new NotificationSettingsPage());
    }

    private void ProtectionChanged(object? sender, ToggledEventArgs e) => UpdateProtection();

    private void UpdateProtection()
    {
        Credentials.IsVisible = Protect.IsToggled;
        if (!Protect.IsToggled) Password.Text = Confirm.Text = "";
        SaveButton.Text = Protect.IsToggled ? "Save protected backup" : "Save backup ZIP";
        ProtectionHint.Text = Protect.IsToggled ? AndroidBackupFile.Hint
            : "Anyone who can open this ZIP can read your health and diary data. Choose a private folder.";
        Status.IsVisible = false;
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.ExportAndroid)) return;
        if (Protect.IsToggled && !EncryptedDiaryFile.CanProtect(Password.Text))
        {
            ShowStatus(AndroidBackupFile.Hint);
            Password.Focus();
            return;
        }
        if (Protect.IsToggled && Password.Text != Confirm.Text)
        {
            ShowStatus("The passwords don’t match. Enter the same password twice.");
            Confirm.Focus();
            return;
        }
        bool protect = Protect.IsToggled;
        var password = protect ? Password.Text!.ToCharArray() : null;
        Password.Text = Confirm.Text = "";
        SetBusy(true);
        ShowStatus("Preparing backup…");
        bool prepared = false;
        try
        {
            string cache = FileSystem.CacheDirectory;
            var createdAt = DateTimeOffset.Now;
            using var archive = AndroidBackupFile.Temporary(cache);
            var summary = await Task.Run(() => diary.StageVerifiedBackup(archive, cache, createdAt.ToUniversalTime(), password));
            if (password != null) Array.Clear(password);
            long bytes = archive.Length;
            string size = bytes < 1_048_576 ? $"{Math.Ceiling(bytes / 1024d):N0} KB" : $"{bytes / 1_048_576d:N1} MB";
            prepared = true;
            if (!IsTopPage)
                return;

            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            ShowStatus($"Backup ready · {size}. Choose a private folder.");
            string stamp = createdAt.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
            string extension = protect ? AndroidBackupFile.Extension : ".zip";
            using var document = await activity.CreateBackupDocumentAsync($"CalorieContext-Android-{stamp}{extension}");
            if (document is null)
            {
                ShowStatus("Backup save canceled.");
                return;
            }

            if (!IsTopPage || !PremiumAccess.Allows(PremiumFeature.ExportAndroid))
            {
                AndroidFileDocument.DiscardNewDocument(document);
                ShowStatus("Backup canceled. Exporting a backup requires Premium.");
                return;
            }
            ShowStatus("Saving and checking the backup…");
            await Task.Run(() => AndroidFileDocument.SaveVerified(document, archive));
            await BackupReminders.VerifiedAsync(protect);
            LastBackup.Text = BackupReminders.Status;
            string entries = summary.Entries == 1 ? "1 diary entry" : $"{summary.Entries:N0} diary entries";
            string foods = summary.FoodSettings == 1 ? "1 personalized food" : $"{summary.FoodSettings:N0} personalized foods";
            var dates = summary.FirstDay is { } start && summary.LastDay is { } end
                ? start == end ? $" · {start:d}" : $" · {start:d} – {end:d}" : "";
            ShowStatus($"Backup saved and verified · {size}\n{entries}{dates}\n{foods} · Recipes {summary.Recipes:N0} · Pantry items {summary.PantryItems:N0}" +
                $"\nActivity check-ins {summary.Activities:N0} · Favorite activities {summary.ActivityFavorites:N0}");
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus("Password protection failed. No backup was exported. Keep your previous copy.");
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 13)
        {
            ShowStatus("The device is low on space. Free up storage and retry. Keep your last verified backup.");
        }
        catch (SqliteException)
        {
            ShowStatus("The diary could not be backed up. Try again.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus(prepared ? "The backup could not be saved or verified. Choose a local folder and try again."
                : "The backup could not be prepared. Check available storage and try again.");
        }
        finally
        {
            if (password != null) Array.Clear(password);
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Options.IsEnabled = !value;
        NavigationPage.SetHasBackButton(this, !value);
        SaveButton.IsEnabled = !value;
        Progress.IsVisible = value;
        Progress.IsRunning = value;
    }

    private void ShowStatus(string message)
    {
        if (!IsTopPage)
            return;
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
