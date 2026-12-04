using Android.Content;
using Android.Provider;
using Microsoft.Data.Sqlite;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

public partial class BackupImportPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private WindowsBackup? backup;
    private ImportPreview? preview;
    private ImportResult? result;
    private bool busy;

    internal BackupImportPage(DiaryStore diary, Action<DateOnly> selectDay)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        InitializeComponent();
    }

    private async void PickClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        SetBusy(true);
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            using var document = await activity.PickBackupAsync();
            if (document is null)
                return;

            ResetPreview();
            ShowStatus("Checking the backup…");
            string cache = FileSystem.CacheDirectory;
            var (name, selected, summary) = await Task.Run(() =>
            {
                var (fileName, contents) = ReadBackup(document, cache);
                return (fileName, contents, diary.PreviewImport(contents));
            });
            ShowPreview(name, selected, summary);
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus("The backup could not be opened. Choose a CalorieContext backup ZIP and try again.");
        }
        catch (SqliteException)
        {
            ShowStatus("The backup diary could not be read or compared with this device's diary. Try another backup.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static (string Name, WindowsBackup Contents) ReadBackup(AndroidUri document, string cache)
    {
        var resolver = Android.App.Application.Context.ContentResolver
            ?? throw new IOException("The Android file provider is unavailable.");
        using var metadata = resolver.Query(document, [IOpenableColumns.DisplayName], null, null, null);
        string name = metadata?.MoveToFirst() == true ? metadata.GetString(0) ?? "Selected backup" : "Selected backup";
        using var stream = resolver.OpenInputStream(document)
            ?? throw new IOException("The backup could not be opened.");
        return (name, WindowsBackupReader.Read(stream, cache));
    }

    private void ResetPreview()
    {
        backup = null;
        preview = null;
        Review.IsVisible = false;
        ContinueButton.IsVisible = false;
        Heading.Text = "Choose a backup";
        Instructions.IsVisible = true;
        ChooseButton.Text = "Choose backup ZIP";
    }

    private void ShowPreview(string fileName, WindowsBackup selected, ImportPreview summary)
    {
        backup = selected;
        preview = summary;
        Heading.Text = "Review backup";
        Instructions.IsVisible = false;
        ChooseButton.Text = "Choose another ZIP";
        Status.IsVisible = false;
        FileName.Text = fileName;
        DateRange.Text = (selected.FirstDay, selected.LastDay) switch
        {
            (DateOnly first, DateOnly last) when first == last => first.ToString("D"),
            (DateOnly first, DateOnly last) => $"{first:d} – {last:d}",
            _ => "No diary entries in this backup."
        };
        NewEntries.Text = $"{summary.NewEntries:N0}";
        AlreadyImported.Text = $"{summary.AlreadyImported:N0}";

        var targets = selected.Targets;
        bool changeTargets = targets.WouldChange(summary.CurrentTargets);
        NoTargets.IsVisible = !targets.HasValues;
        TargetValues.IsVisible = targets.HasValues;
        Calories.Text = $"Calories  {Nutrition.FormatCalories(targets.Calories)}";
        Protein.Text = $"Protein  {Nutrition.FormatGrams(targets.Protein)}";
        Carbs.Text = $"Carbs  {Nutrition.FormatGrams(targets.Carbs)}";
        Fat.Text = $"Fat  {Nutrition.FormatGrams(targets.Fat)}";
        TargetOption.IsVisible = changeTargets;
        UseTargets.IsToggled = changeTargets && !summary.CurrentTargets.HasValues;
        TargetStatus.IsVisible = targets.HasValues && (!changeTargets || summary.CurrentTargets.HasValues);
        TargetStatus.Text = changeTargets
            ? "This updates the matching targets on this device."
            : "These targets are already set on this device.";
        Review.IsVisible = true;
        ContinueButton.IsVisible = true;
        SemanticScreenReader.Default.Announce($"{summary.NewEntries:N0} entries to add. {summary.AlreadyImported:N0} already imported.");
    }

    private void TargetsToggled(object? sender, ToggledEventArgs e) => UpdateAction();

    private bool IncludeTargets => TargetOption.IsVisible && UseTargets.IsToggled;

    private void UpdateAction()
    {
        if (result is not null)
        {
            ContinueButton.IsEnabled = !busy;
            return;
        }

        int newEntries = preview?.NewEntries ?? 0;
        ContinueButton.IsEnabled = !busy && (newEntries > 0 || IncludeTargets);
        ContinueButton.Text = newEntries switch
        {
            1 => "Import 1 entry",
            > 1 => $"Import {newEntries:N0} entries",
            _ when TargetOption.IsVisible => "Import targets",
            _ when preview?.AlreadyImported > 0 => "Backup already imported",
            _ => "Nothing to import"
        };
    }

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        if (result is not null)
        {
            if ((result.LatestAddedDay ?? backup?.LastDay) is DateOnly day)
                selectDay(day);
            await Navigation.PopAsync();
            return;
        }

        if (backup is not { } selected || preview is null)
            return;

        bool useTargets = IncludeTargets;
        SetBusy(true);
        ShowStatus("Importing…");
        try
        {
            var imported = await Task.Run(() => diary.Import(selected, useTargets));
            ShowResult(imported);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            ShowStatus("The import could not be completed. Try again.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowResult(ImportResult imported)
    {
        result = imported;
        Heading.Text = "Import complete";
        ChooseButton.IsVisible = false;
        Review.IsVisible = false;
        Status.IsVisible = false;
        AddedSummary.Text = imported.AddedEntries == 1
            ? "1 diary entry added."
            : $"{imported.AddedEntries:N0} diary entries added.";
        SkippedSummary.Text = $"{imported.AlreadyImported:N0} already imported and skipped.";
        SkippedSummary.IsVisible = imported.AlreadyImported > 0;
        TargetsSummary.IsVisible = imported.AppliedTargets;
        Result.IsVisible = true;
        ContinueButton.Text = (imported.LatestAddedDay ?? backup?.LastDay) is DateOnly day
            ? $"View {day:MMM d} diary"
            : "Back to diary";
        SemanticScreenReader.Default.Announce($"{Heading.Text}. {AddedSummary.Text}");
    }

    private void SetBusy(bool value)
    {
        busy = value;
        ChooseButton.IsEnabled = !value;
        UseTargets.IsEnabled = !value;
        Activity.IsVisible = value;
        Activity.IsRunning = value;
        UpdateAction();
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
