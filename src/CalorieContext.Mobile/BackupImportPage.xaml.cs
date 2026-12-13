using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

public partial class BackupImportPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private readonly bool encryptedDiary;
    private readonly SharedDiaryDocument? sharedDocument;
    private AndroidUri? lockedDocument;
    private WindowsBackup? backup;
    private ImportPreview? preview;
    private ImportResult? result;
    private IReadOnlyDictionary<Guid, WindowsDiaryChoice>? choices;
    private IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices;
    private IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices;
    private IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices;
    private bool busy;
    private bool reviewOpening;

    internal BackupImportPage(DiaryStore diary, Action<DateOnly> selectDay, bool encryptedDiary = false,
        SharedDiaryDocument? sharedDocument = null)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        this.encryptedDiary = encryptedDiary || sharedDocument is not null;
        this.sharedDocument = sharedDocument;
        InitializeComponent();
        if (this.encryptedDiary)
        {
            Title = "Import encrypted diary";
            ResetPreview();
            Instructions.Text = "Choose the encrypted diary file you exported from CalorieContext for Windows.";
            TargetSection.IsVisible = false;
            UnlockPassphrase.MaxLength = EncryptedDiaryFile.MaximumPassphraseLength;
            if (sharedDocument is not null)
            {
                ChooseButton.IsVisible = Instructions.IsVisible = false;
                OpenLockedDocument(null, sharedDocument.Name);
            }
        }
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private string? SharedFingerprint => sharedDocument?.Contents.Fingerprint;

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (!busy && !Navigation.NavigationStack.Contains(this))
        {
            ClearLockedDocument();
            ClearBackup();
        }
    }

    private async void PickClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        SetBusy(true);
        AndroidUri? document = null;
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            document = await (encryptedDiary ? activity.PickDocumentAsync() : activity.PickBackupAsync());
            if (document is null || !IsTopPage)
                return;

            ResetPreview();
            if (encryptedDiary)
            {
                OpenLockedDocument(document, AndroidFileDocument.ReadName(document, "Selected diary file"));
                document = null;
                return;
            }

            ShowStatus("Checking the backup…");
            string cache = FileSystem.CacheDirectory;
            var (name, selected, summary) = await Task.Run(() =>
            {
                var (fileName, contents) = ReadBackup(document, cache);
                try { return (fileName, contents, diary.PreviewImport(contents)); }
                catch
                {
                    contents.Dispose();
                    throw;
                }
            });
            if (!IsTopPage)
            {
                selected.Dispose();
                return;
            }
            ShowPreview(name, selected, summary);
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.SecurityException)
        {
            ShowStatus(encryptedDiary ? "The diary file could not be opened. Choose it again."
                : "The backup could not be opened. Choose a CalorieContext backup ZIP and try again.");
        }
        catch (SqliteException)
        {
            ShowStatus("The backup diary could not be read or compared with this device's diary. Try another backup.");
        }
        finally
        {
            document?.Dispose();
            SetBusy(false);
        }
    }

    private void OpenLockedDocument(AndroidUri? document, string name)
    {
        lockedDocument = document;
        FileToUnlock.Text = name;
        UnlockSection.IsVisible = true;
        Heading.Text = "Unlock diary";
        ChooseButton.Text = "Choose another file";
        Status.IsVisible = false;
    }

    private async void UnlockClicked(object? sender, EventArgs e)
    {
        if (busy || !UnlockSection.IsVisible || (lockedDocument is null && sharedDocument is null))
            return;
        string passphrase = UnlockPassphrase.Text ?? "";
        if (!EncryptedDiaryFile.CanUnlock(passphrase))
        {
            ShowStatus("Enter the passphrase for the diary file.");
            return;
        }

        string name = FileToUnlock.Text;
        var document = lockedDocument;
        UnlockPassphrase.Text = "";
        SetBusy(true);
        ShowStatus("Unlocking diary…");
        try
        {
            var (contents, summary) = await Task.Run(() =>
            {
                var file = ReadEncryptedDiary(document, passphrase);
                var selected = WindowsBackup.FromDiaryTransfer(file);
                return (selected, diary.PreviewImport(selected, SharedFingerprint));
            });
            ClearLockedDocument();
            if (IsTopPage)
                ShowPreview(name, contents, summary);
            else
                contents.Dispose();
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
            or Java.IO.IOException or Java.Lang.SecurityException or CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus(sharedDocument is null ? "The diary file could not be unlocked. Choose it again and retry."
                : "The diary file could not be opened. Go back and check the shared folder again.");
        }
        finally { SetBusy(false); }
    }

    private AndroidDiaryFile ReadEncryptedDiary(AndroidUri? document, string passphrase)
    {
        if (sharedDocument is { } shared)
            return shared.Contents.Unlock(DiaryTransferSource.Windows, passphrase);
        using var stream = AndroidFileDocument.OpenRead(document
            ?? throw new IOException("The diary file is unavailable."));
        return EncryptedDiaryFile.Read(stream, DiaryTransferSource.Windows, passphrase);
    }

    private static (string Name, WindowsBackup Contents) ReadBackup(AndroidUri document, string cache)
    {
        var (name, contents) = AndroidFileDocument.Open(document);
        using var stream = contents;
        return (name, WindowsBackupReader.Read(stream, cache));
    }

    private void ResetPreview()
    {
        ClearLockedDocument();
        ClearBackup();
        preview = null;
        choices = null;
        waterChoices = null;
        noteChoices = null;
        weightChoices = null;
        Review.IsVisible = false;
        ContinueButton.IsVisible = false;
        Heading.Text = encryptedDiary ? "Choose a diary file" : "Choose a backup";
        Instructions.IsVisible = true;
        ChooseButton.Text = encryptedDiary ? "Choose encrypted file" : "Choose backup ZIP";
    }

    private void ClearLockedDocument()
    {
        lockedDocument?.Dispose();
        lockedDocument = null;
        UnlockPassphrase.Text = "";
        UnlockSection.IsVisible = false;
    }

    private void ClearBackup()
    {
        backup?.Dispose();
        backup = null;
    }

    private void ShowPreview(string fileName, WindowsBackup selected, ImportPreview summary, bool preserveSelections = false)
    {
        var previousSections = SelectedSections;
        bool previousTargets = IncludeTargets;
        backup = selected;
        preview = summary;
        choices = null;
        waterChoices = null;
        noteChoices = null;
        weightChoices = null;
        Heading.Text = encryptedDiary ? "Review encrypted diary" : "Review backup";
        Instructions.IsVisible = false;
        ChooseButton.Text = encryptedDiary ? "Choose another file" : "Choose another ZIP";
        Status.IsVisible = false;
        FileName.Text = fileName;
        DateRange.Text = (selected.FirstDay, selected.LastDay) switch
        {
            (DateOnly first, DateOnly last) when first == last => first.ToString("D"),
            (DateOnly first, DateOnly last) => $"{first:d} – {last:d}",
            _ => "No diary entries in this file."
        };
        NewEntries.Text = $"{summary.NewEntries:N0}";
        AlreadyImported.Text = $"{summary.AlreadyImported:N0}";
        UseDiary.IsToggled = UseDiary.IsEnabled = summary.NewEntries + summary.EntriesToLink + summary.DiaryChanges.Count > 0;
        DiaryLinkCount.IsVisible = summary.EntriesToLink > 0;
        DiaryLinkCount.Text = $"{summary.EntriesToLink:N0} existing {(summary.EntriesToLink == 1 ? "entry" : "entries")} to link";
        ReviewDifferences.IsVisible = DiaryChangeCount.IsVisible = summary.DiaryChanges.Count > 0;
        ShowChoiceCount(summary.DiaryChanges.Count);
        WaterSection.IsVisible = selected.Water.Count > 0;
        WaterOption.IsVisible = ReviewWater.IsVisible = summary.WaterChanges.Count > 0;
        UseWater.IsToggled = summary.WaterChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Water));
        ShowWaterChoiceCount(summary.WaterChanges.Count);
        NotesSection.IsVisible = selected.Notes.Count > 0;
        NotesOption.IsVisible = ReviewNotes.IsVisible = summary.NoteChanges.Count > 0;
        UseNotes.IsToggled = summary.NoteChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Notes));
        ShowNoteChoiceCount(summary.NoteChanges.Count);
        WeightsSection.IsVisible = selected.Weights.Count > 0;
        WeightsOption.IsVisible = ReviewWeights.IsVisible = summary.WeightChanges.Count > 0;
        UseWeights.IsToggled = summary.WeightChanges.Count > 0 &&
            (!preserveSelections || previousSections.HasFlag(WindowsImportSections.Weights));
        ShowWeightChoiceCount(summary.WeightChanges.Count);
        HealthSections.IsVisible = summary.Labs.Total + summary.MedicationNotes.Total + summary.Documents.Total > 0;
        ShowOption(LabOption, UseLabs, LabCounts, summary.Labs);
        ShowOption(MedicationOption, UseMedication, MedicationCounts, summary.MedicationNotes);
        ShowOption(DocumentOption, UseDocuments, DocumentCounts, summary.Documents);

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
        if (preserveSelections)
        {
            UseDiary.IsToggled = UseDiary.IsEnabled && previousSections.HasFlag(WindowsImportSections.Diary);
            UseLabs.IsToggled = UseLabs.IsEnabled && previousSections.HasFlag(WindowsImportSections.Labs);
            UseMedication.IsToggled = UseMedication.IsEnabled && previousSections.HasFlag(WindowsImportSections.MedicationNotes);
            UseDocuments.IsToggled = UseDocuments.IsEnabled && previousSections.HasFlag(WindowsImportSections.Documents);
            UseTargets.IsToggled = changeTargets && previousTargets;
        }
        Review.IsVisible = true;
        ContinueButton.IsVisible = true;
        SemanticScreenReader.Default.Announce("File ready to review. Choose which records to import.");
    }

    private async void ReviewDifferencesClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { DiaryChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WindowsDiaryReviewPage(summary.DiaryChanges, choices, selected =>
            {
                choices = selected;
                ShowChoiceCount(summary.DiaryChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowChoiceCount(int count) => DiaryChangeCount.Text = choices is null
        ? $"{count:N0} {(count == 1 ? "difference" : "differences")} to review"
        : $"{choices.Values.Count(choice => choice.UseWindows):N0} use Windows · {choices.Values.Count(choice => !choice.UseWindows):N0} keep Android";

    private async void ReviewWaterClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { WaterChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WaterDiaryReviewPage(summary.WaterChanges, waterChoices, selected =>
            {
                waterChoices = selected;
                ShowWaterChoiceCount(summary.WaterChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowWaterChoiceCount(int count) => WaterCounts.Text = count == 0 ? "The water totals match your diary."
        : waterChoices is null ? $"{count:N0} {(count == 1 ? "day" : "days")} to review"
        : $"{waterChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {waterChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewNotesClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { NoteChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new DiaryNoteReviewPage(summary.NoteChanges, noteChoices, selected =>
            {
                noteChoices = selected;
                ShowNoteChoiceCount(summary.NoteChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowNoteChoiceCount(int count) => NoteCounts.Text = count == 0 ? "The notes match your diary."
        : noteChoices is null ? $"{count:N0} {(count == 1 ? "date" : "dates")} to review"
        : $"{noteChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {noteChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private async void ReviewWeightsClicked(object? sender, EventArgs e)
    {
        if (busy || reviewOpening || preview is not { WeightChanges.Count: > 0 } summary)
            return;
        reviewOpening = true;
        try
        {
            await Navigation.PushAsync(new WeightDiaryReviewPage(summary.WeightChanges, weightChoices, selected =>
            {
                weightChoices = selected;
                ShowWeightChoiceCount(summary.WeightChanges.Count);
                UpdateAction();
            }));
        }
        finally { reviewOpening = false; }
    }

    private void ShowWeightChoiceCount(int count) => WeightCounts.Text = count == 0 ? "The weight check-ins match your diary."
        : weightChoices is null ? $"{count:N0} {(count == 1 ? "date" : "dates")} to review"
        : $"{weightChoices.Values.Count(choice => choice.UseIncoming):N0} use Windows · {weightChoices.Values.Count(choice => !choice.UseIncoming):N0} keep Android";

    private static void ShowOption(Grid option, Switch choice, Label counts, ImportCounts records)
    {
        option.IsVisible = records.Total > 0;
        choice.IsToggled = choice.IsEnabled = records.Added > 0;
        counts.Text = records.Added == 0 ? $"{records.Skipped:N0} already imported"
            : $"{records.Added:N0} to add · {records.Skipped:N0} already imported";
    }

    private void SelectionChanged(object? sender, ToggledEventArgs e) => UpdateAction();

    private bool IncludeTargets => TargetOption.IsVisible && UseTargets.IsToggled;

    private WindowsImportSections SelectedSections =>
        (UseDiary.IsToggled ? WindowsImportSections.Diary : 0) |
        (UseWater.IsToggled ? WindowsImportSections.Water : 0) |
        (UseNotes.IsToggled ? WindowsImportSections.Notes : 0) |
        (UseWeights.IsToggled ? WindowsImportSections.Weights : 0) |
        (UseLabs.IsToggled ? WindowsImportSections.Labs : 0) |
        (UseMedication.IsToggled ? WindowsImportSections.MedicationNotes : 0) |
        (UseDocuments.IsToggled ? WindowsImportSections.Documents : 0);

    private void UpdateAction()
    {
        if (result is not null)
        {
            ContinueButton.IsEnabled = !busy;
            return;
        }

        if (preview is not { } summary)
        {
            ContinueButton.IsEnabled = false;
            return;
        }
        var sections = SelectedSections;
        if (MissingReview(summary, sections) is string message)
        {
            ContinueButton.IsEnabled = false;
            ContinueButton.Text = message;
            return;
        }
        ContinueButton.IsEnabled = !busy && (sections != 0 || IncludeTargets);
        int healthToAdd = summary.Labs.Added + summary.MedicationNotes.Added + summary.Documents.Added;
        int alreadyImported = summary.AlreadyImported + summary.Labs.Skipped + summary.MedicationNotes.Skipped + summary.Documents.Skipped;
        ContinueButton.Text = sections switch
        {
            WindowsImportSections.Diary when summary.DiaryChanges.Count > 0 && summary.NewEntries + summary.EntriesToLink == 0 && !IncludeTargets
                => "Apply diary choices",
            WindowsImportSections.Diary when summary.DiaryChanges.Count > 0 => "Import selected",
            WindowsImportSections.Diary when IncludeTargets => "Import selected",
            WindowsImportSections.Diary when summary.EntriesToLink > 0 && summary.NewEntries == 0 => "Link diary entries",
            WindowsImportSections.Diary when summary.EntriesToLink > 0 => "Import and link diary entries",
            WindowsImportSections.Diary when summary.NewEntries == 1 => "Import 1 entry",
            WindowsImportSections.Diary => $"Import {summary.NewEntries:N0} entries",
            WindowsImportSections.Water when !IncludeTargets => "Apply water choices",
            WindowsImportSections.Notes when !IncludeTargets => "Apply note choices",
            WindowsImportSections.Weights when !IncludeTargets => "Apply weight choices",
            not 0 => "Import selected",
            _ when IncludeTargets => "Import targets",
            _ when summary.NewEntries + summary.EntriesToLink + summary.DiaryChanges.Count + summary.WaterChanges.Count +
                summary.NoteChanges.Count + summary.WeightChanges.Count > 0 ||
                healthToAdd > 0 || TargetOption.IsVisible
                => "Choose what to import",
            _ when alreadyImported > 0 || backup?.Water.Count > 0 || backup?.Notes.Count > 0 || backup?.Weights.Count > 0
                => encryptedDiary ? "Diary already imported" : "Backup already imported",
            _ => "Nothing to import"
        };
    }

    private string? MissingReview(ImportPreview summary, WindowsImportSections sections)
    {
        if (sections.HasFlag(WindowsImportSections.Notes) && summary.NoteChanges.Count > 0 && noteChoices is null)
            return "Review diary notes first";
        if (sections.HasFlag(WindowsImportSections.Water) && summary.WaterChanges.Count > 0 && waterChoices is null)
            return "Review water totals first";
        if (sections.HasFlag(WindowsImportSections.Diary) && summary.DiaryChanges.Count > 0 && choices is null)
            return "Review diary differences first";
        if (sections.HasFlag(WindowsImportSections.Weights) && summary.WeightChanges.Count > 0 && weightChoices is null)
            return "Review weight check-ins first";
        return null;
    }

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;

        if (result is not null)
        {
            if (result.LatestDiaryDay is DateOnly day)
                selectDay(day);
            await Navigation.PopAsync();
            return;
        }

        if (backup is not { } selected || preview is not { } summary)
            return;

        bool useTargets = IncludeTargets;
        var sections = SelectedSections;
        if ((sections == 0 && !useTargets) || MissingReview(summary, sections) is not null)
            return;
        var decisions = choices;
        var waterDecisions = waterChoices;
        var noteDecisions = noteChoices;
        var weightDecisions = weightChoices;
        SetBusy(true);
        ShowStatus("Importing…");
        try
        {
            var imported = await Task.Run(() => diary.Import(selected, useTargets, sections, decisions, SharedFingerprint,
                waterDecisions, noteDecisions, weightDecisions));
            sharedDocument?.Folder.MarkImported();
            ClearBackup();
            if (IsTopPage)
                ShowResult(imported);
        }
        catch (DiaryReviewRequiredException)
        {
            try
            {
                var latest = await Task.Run(() => diary.PreviewImport(selected, SharedFingerprint));
                if (IsTopPage)
                {
                    ShowPreview(FileName.Text, selected, latest, preserveSelections: true);
                    ShowStatus("The diary changed. Review the refreshed preview before importing.");
                }
            }
            catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
            {
                ResetPreview();
                ShowStatus(sharedDocument is null ? "The diary could not be compared. Choose the file to try again."
                    : "The diary could not be compared. Go back and check the shared folder again.");
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or IOException)
        {
            ShowStatus("The import could not be completed. Try again.");
        }
        finally
        {
            SetBusy(false);
            if (!IsTopPage)
                ClearBackup();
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
        AddedSummary.IsVisible = imported.AddedEntries > 0;
        UpdatedSummary.Text = imported.UpdatedEntries == 1 ? "1 diary entry updated from Windows."
            : $"{imported.UpdatedEntries:N0} diary entries updated from Windows.";
        UpdatedSummary.IsVisible = imported.UpdatedEntries > 0;
        KeptSummary.Text = imported.KeptAndroid == 1 ? "Kept 1 Android diary entry."
            : $"Kept {imported.KeptAndroid:N0} Android diary entries.";
        KeptSummary.IsVisible = imported.KeptAndroid > 0;
        LinkedSummary.Text = $"Linked {imported.LinkedEntries:N0} existing {(imported.LinkedEntries == 1 ? "entry" : "entries")}.";
        LinkedSummary.IsVisible = imported.LinkedEntries > 0;
        SkippedSummary.Text = imported.AlreadyImported == 1 ? "1 diary entry already on Android."
            : $"{imported.AlreadyImported:N0} diary entries already on Android.";
        SkippedSummary.IsVisible = imported.AlreadyImported > 0;
        string[] waterLines =
        [
            imported.WaterUpdated > 0 ? $"Updated water for {imported.WaterUpdated:N0} {(imported.WaterUpdated == 1 ? "day" : "days")}." : "",
            imported.WaterKept > 0 ? $"Kept Android water totals for {imported.WaterKept:N0} {(imported.WaterKept == 1 ? "day" : "days")}." : ""
        ];
        WaterSummary.Text = string.Join("\n", waterLines.Where(line => line.Length > 0));
        WaterSummary.IsVisible = WaterSummary.Text.Length > 0;
        string[] noteLines =
        [
            imported.NotesUpdated > 0 ? $"Updated diary notes for {imported.NotesUpdated:N0} {(imported.NotesUpdated == 1 ? "day" : "days")}." : "",
            imported.NotesKept > 0 ? $"Kept Android diary notes for {imported.NotesKept:N0} {(imported.NotesKept == 1 ? "day" : "days")}." : ""
        ];
        NotesSummary.Text = string.Join("\n", noteLines.Where(line => line.Length > 0));
        NotesSummary.IsVisible = NotesSummary.Text.Length > 0;
        string[] weightLines =
        [
            imported.WeightsUpdated > 0 ? $"Updated weight check-ins for {imported.WeightsUpdated:N0} {(imported.WeightsUpdated == 1 ? "day" : "days")}." : "",
            imported.WeightsKept > 0 ? $"Kept Android weight check-ins for {imported.WeightsKept:N0} {(imported.WeightsKept == 1 ? "day" : "days")}." : ""
        ];
        WeightsSummary.Text = string.Join("\n", weightLines.Where(line => line.Length > 0));
        WeightsSummary.IsVisible = WeightsSummary.Text.Length > 0;
        string[] healthLines =
        [
            HealthLine(imported.Labs, "lab result", "lab results"),
            HealthLine(imported.MedicationNotes, "medication note", "medication notes"),
            HealthLine(imported.Documents, "document", "documents")
        ];
        HealthSummary.Text = string.Join("\n", healthLines.Where(line => line.Length > 0));
        HealthSummary.IsVisible = HealthSummary.Text.Length > 0;
        TargetsSummary.IsVisible = imported.AppliedTargets;
        Result.IsVisible = true;
        ContinueButton.Text = imported.LatestDiaryDay is DateOnly day
            ? $"View {day:MMM d} diary"
            : "Back to diary";
        SemanticScreenReader.Default.Announce(Heading.Text);
    }

    private static string HealthLine(ImportCounts counts, string singular, string plural) => counts.Total == 0 ? ""
        : $"{counts.Added:N0} {(counts.Added == 1 ? singular : plural)} added"
          + (counts.Skipped > 0 ? $" · {counts.Skipped:N0} already imported" : "");

    private void SetBusy(bool value)
    {
        busy = value;
        ChooseButton.IsEnabled = !value;
        UnlockSection.IsEnabled = !value;
        Review.IsEnabled = !value;
        Activity.IsVisible = value;
        Activity.IsRunning = value;
        NavigationPage.SetHasBackButton(this, !value);
        UpdateAction();
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
