using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;
using System.Security.Cryptography;

namespace CalorieContext.Mobile;

public partial class DiaryTransferPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly>? selectDay;
    private readonly DateOnly day;
    private readonly AndroidSharedDiaryFolder? sharedFolder;
    private (DateTime? From, DateTime? Through)? diaryDates;
    private bool busy;
    private bool opening;

    internal DiaryTransferPage(DiaryStore diary, DateOnly selectedDay, Action<DateOnly>? selectDay = null,
        AndroidSharedDiaryFolder? sharedFolder = null)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.sharedFolder = sharedFolder;
        day = selectedDay;
        InitializeComponent();
        if (Encrypted)
        {
            Title = sharedFolder is null ? "Encrypted diary transfer" : "Send diary";
            PassphraseFields.IsVisible = true;
            ImportButton.IsVisible = SharedFolderButton.IsVisible = sharedFolder is null;
            ContentsField.IsVisible = true;
            ContentsMode.ItemsSource = DiaryExportContent.Options.ToArray();
            ContentsMode.SelectedIndex = 0;
            ExportPassphrase.MaxLength = ConfirmPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
            PassphraseHint.Text = EncryptedDiaryFile.PassphraseHint;
        }
        From.Date = ReportRange.EndingOn(selectedDay, 7).Start.ToDateTime(TimeOnly.MinValue);
        Through.Date = selectedDay.ToDateTime(TimeOnly.MinValue);
        ContentsChanged(null, EventArgs.Empty);
    }

    private bool Encrypted => selectDay is not null || sharedFolder is not null;
    private DiaryExportContent ContentToSend => ContentsMode.SelectedItem as DiaryExportContent ?? DiaryExportContent.Options[0];
    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    private void DateChanged(object? sender, DateChangedEventArgs e) => UpdateDates();

    private void ContentsChanged(object? sender, EventArgs e)
    {
        if (DateRangeCard is null || ContentsMode is null || SaveButton is null)
            return;
        var selection = ContentToSend;
        DateRangeCard.IsVisible = selection.HasDateRange;
        if ((selection.IncludeMealDrafts || selection.IncludeCalendar) && diaryDates is null)
        {
            diaryDates = (From.Date, Through.Date);
            var range = ReportRange.StartingOn(day, selection.IncludeCalendar ? 28 : 7);
            From.Date = range.Start.ToDateTime(TimeOnly.MinValue);
            Through.Date = range.End.ToDateTime(TimeOnly.MinValue);
        }
        else if (!selection.IncludeMealDrafts && !selection.IncludeCalendar && diaryDates is { } dates)
        {
            (From.Date, Through.Date) = dates;
            diaryDates = null;
        }
        if (Encrypted)
        {
            Instructions.Text = selection.IncludeCalendar && selection.IncludeTemplates
                ? "Send custom days, complete weeks and all saved templates in one file. Review the dates and counts before sending." :
                selection.IncludeCalendar ? "Send custom days and complete weeks, including water goals. Profile defaults stay on each device." :
            selection.IncludeTemplates ? "Send reusable target templates. This leaves scheduled dates unchanged." :
            selection.IncludeMealDrafts ? "Choose the dates with the drafts you want to send." :
                sharedFolder is not null ? $"Send to {sharedFolder.Name}." :
                selection.IncludeSavedMeals ? "Saved meals carry each food’s recorded portion and nutrition." :
                selection.IncludeCustomFoods ? "This sends the foods saved in Custom Foods." :
                selection.IncludeDiary ? "The date range applies to diary records." : "Daily targets reflect your current settings.";
            if (selection.IncludeDiary)
                Instructions.Text += " Includes food, water, notes, weight and activity check-ins with their recorded calories. Favorite activities and linked watch readings stay on Android.";
            string contents = selection.IncludeCalendar && selection.IncludeTemplates ? "target plan" : selection.IncludeCalendar ? "schedule" : selection.IncludeTemplates ? "templates" :
            selection.IncludeMealDrafts ? "meal drafts" : selection.IncludeSavedMeals ? "saved meals" : selection.IncludeCustomFoods ? "custom foods" :
                selection.IncludeDiary ? "diary" : "daily targets";
            SaveButton.Text = selection.IncludeCalendar || selection.IncludeTemplates ? "Review target export" :
                sharedFolder is null ? $"Save encrypted {contents}" : $"Send {contents}";
        }
        UpdateDates();
    }

    private void UpdateDates()
    {
        if (SaveButton is null || From is null || Through is null || busy)
            return;
        bool valid = !ContentToSend.HasDateRange || From.Date is DateTime start && Through.Date is DateTime end && start <= end;
        SaveButton.IsEnabled = valid;
        ShowStatus(valid ? null : "Choose an end date on or after the start date.");
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || opening || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;

        var selection = ContentToSend;
        DateOnly start = day, end = day;
        if (selection.HasDateRange)
        {
            if (From.Date is not DateTime first || Through.Date is not DateTime last || first > last)
                return;
            start = DateOnly.FromDateTime(first);
            end = DateOnly.FromDateTime(last);
        }

        string? passphrase = null;
        if (Encrypted)
        {
            passphrase = ExportPassphrase.Text;
            if (!EncryptedDiaryFile.CanProtect(passphrase))
            {
                ShowStatus(EncryptedDiaryFile.PassphraseHint);
                return;
            }
            if (!string.Equals(passphrase, ConfirmPassphrase.Text, StringComparison.Ordinal))
            {
                ShowStatus("The two passphrases must match.");
                return;
            }
        }

        busy = true;
        DateFields.IsEnabled = PassphraseFields.IsEnabled = SaveButton.IsEnabled = ImportButton.IsEnabled = false;
        ContentsMode.IsEnabled = false;
        SharedFolderButton.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Progress.IsVisible = Progress.IsRunning = true;
        ShowStatus("Preparing diary file…");
        try
        {
            AndroidDiaryFile? reviewed = null;
            if (passphrase != null && (selection.IncludeCalendar || selection.IncludeTemplates))
            {
                var preview = await Task.Run(() => diary.PreviewCalendarExport(start, end, selection));
                if (!IsTopPage) return;
                if (!await DisplayAlertAsync("Review target export", preview.Summary,
                    sharedFolder is null ? "Choose file" : "Send", "Cancel") || !IsTopPage)
                {
                    ShowStatus("Export canceled. Nothing was sent.");
                    return;
                }
                reviewed = preview.File;
            }
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
            var file = reviewed ?? await Task.Run(() => diary.ReadDiaryTransfer(start, end, includeDailyDetails: passphrase is not null,
                includeTargets: passphrase is not null && selection.IncludeTargets, includeDiary: selection.IncludeDiary,
                includeCustomFoods: passphrase is not null && selection.IncludeCustomFoods,
                includeSavedMeals: passphrase is not null && selection.IncludeSavedMeals,
                includeMealDrafts: passphrase is not null && selection.IncludeMealDrafts,
                includeCalendar: passphrase is not null && selection.IncludeCalendar,
                includeTemplates: passphrase is not null && selection.IncludeTemplates));
            if (!IsTopPage || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
                return;
            if (!file.HasContents)
            {
                ShowStatus(selection.IncludeCalendar ? "There are no custom targets in this range." :
                    selection.IncludeTemplates ? "Save a target template first." :
                    selection.IncludeMealDrafts ? "There are no Meal Planner drafts to send in this date range." :
                    selection.IncludeSavedMeals ? "There are no saved meals to send." :
                    selection.IncludeCustomFoods ? "There are no custom foods to send." :
                    Encrypted ? "There are no diary records to send in this date range."
                    : "There are no food entries in this date range.");
                return;
            }
            Action<Stream> write = passphrase is null ? file.Write
                : output => EncryptedDiaryFile.Write(output, file, DiaryTransferSource.Android, passphrase);
            if (sharedFolder is not null)
            {
                await Task.Run(() => sharedFolder.Send(write));
                ShowStatus($"Sent {file.DescribeContents()}. " +
                    "On Windows, open the shared diary folder and choose Check for updates.");
                return;
            }
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");

            string name = passphrase is null
                ? FormattableString.Invariant($"CalorieContext-Android-Diary-{file.Start:yyyy-MM-dd}-to-{file.End:yyyy-MM-dd}.json")
                : "CalorieContext-Android" + EncryptedDiaryFile.Extension;
            if (await AndroidFileDocument.SaveAsync(activity, name,
                    passphrase is null ? "application/json" : "application/octet-stream", write,
                    verify: true, required: PremiumFeature.Transfer))
                ShowStatus($"Saved {file.DescribeContents()}. " +
                    (passphrase is null ? "On your PC, open File → Import Android diary."
                        : "On your PC, open File → Encrypted diary transfer → Import encrypted diary."));
            else
                ShowStatus("Diary export canceled.");
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or ActivityNotFoundException or Java.IO.IOException or Java.Lang.RuntimeException
            or CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus(sharedFolder is null ? "The diary file could not be saved. Try again or choose another folder."
                : "The diary file could not be sent. Check that the shared folder is available and try again.");
        }
        finally
        {
            busy = false;
            DateFields.IsEnabled = PassphraseFields.IsEnabled = SaveButton.IsEnabled = ImportButton.IsEnabled = true;
            ContentsMode.IsEnabled = true;
            SharedFolderButton.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
            Progress.IsRunning = Progress.IsVisible = false;
        }
    }

    private async void SharedFolderClicked(object? sender, EventArgs e)
    {
        if (busy || opening || selectDay is null || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;

        opening = true;
        try
        {
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
            await Navigation.PushAsync(new SharedDiaryFolderPage(diary, day, selectDay));
        }
        finally { opening = false; }
    }

    private async void ImportClicked(object? sender, EventArgs e)
    {
        if (busy || opening || selectDay is null || !await PremiumAccess.RequireAsync(this, PremiumFeature.Transfer))
            return;

        opening = true;
        try
        {
            ExportPassphrase.Text = ConfirmPassphrase.Text = "";
            await Navigation.PushAsync(new BackupImportPage(diary, selectDay, encryptedDiary: true));
        }
        finally { opening = false; }
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message ?? "";
        Status.IsVisible = message is not null;
        if (message is not null && IsTopPage)
            SemanticScreenReader.Default.Announce(message);
    }
}
