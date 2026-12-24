using System.Globalization;
using Android.Content;
using Microsoft.Data.Sqlite;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

public partial class BackupRestorePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> selectDay;
    private PreparedAndroidBackup? backup;
    private FileStream? locked;
    private char[]? recoveryPassword;
    private AndroidBackupSummary? restored;
    internal Action? RestoreCompleted { get; init; }
    private bool busy;

    internal BackupRestorePage(DiaryStore diary, Action<DateOnly> selectDay)
    {
        this.diary = diary;
        this.selectDay = selectDay;
        InitializeComponent();
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override bool OnBackButtonPressed() => busy || base.OnBackButtonPressed();

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (!Navigation.NavigationStack.Contains(this))
            ClearBackup();
    }

    private async void PickClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.ImportAndroid) || busy || !IsTopPage) return;
        SetBusy(true);
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity)
                throw new IOException("Could not open the Android file picker.");
            using var document = await activity.PickBackupAsync();
            if (document is null || !IsTopPage)
                return;

            ClearBackup();
            Heading.Text = "Choose a backup";
            Instructions.IsVisible = true;
            ChooseButton.Text = "Choose Android backup";
            Review.IsVisible = false;
            ContinueButton.IsVisible = false;
            ShowStatus("Checking the backup…");

            string cache = FileSystem.CacheDirectory;
            var (name, selection) = await Task.Run(() =>
            {
                var (fileName, contents) = AndroidFileDocument.Open(document);
                using var stream = contents;
                return (fileName, AndroidBackupFile.Open(stream, cache));
            });
            if (!IsTopPage)
            {
                selection.Preview?.Dispose();
                selection.Locked?.Dispose();
                return;
            }
            if (selection.Locked != null)
            {
                locked = selection.Locked;
                SelectedName.Text = name;
                UnlockPanel.IsVisible = true;
                Status.IsVisible = false;
                Heading.Text = "Protected backup";
                ChooseButton.Text = "Choose another backup";
                Instructions.IsVisible = false;
            }
            else
            {
                backup = selection.Preview!;
                ShowPreview(name, backup.Summary);
            }
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message);
        }
        catch (SqliteException)
        {
            ShowStatus("The diary database in this Android backup could not be read. Choose another backup.");
        }
        catch (Exception error) when (IsFileError(error))
        {
            ShowStatus("Couldn’t open the Android backup. Check available space or choose a complete local copy.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void UnlockClicked(object? sender, EventArgs e)
    {
        if (busy || locked is not { } file) return;
        if (string.IsNullOrWhiteSpace(Password.Text))
        {
            ShowStatus("Enter the password used to protect this backup.");
            return;
        }
        var password = Password.Text.ToCharArray();
        Password.Text = "";
        SetBusy(true);
        ShowStatus("Unlocking and checking the backup…");
        try
        {
            string cache = FileSystem.CacheDirectory;
            var prepared = await Task.Run(() => AndroidBackupFile.Unlock(file, cache, password));
            if (!IsTopPage)
            {
                prepared.Dispose();
                return;
            }
            backup = prepared;
            recoveryPassword = password;
            file.Dispose();
            locked = null;
            UnlockPanel.IsVisible = false;
            ShowPreview(SelectedName.Text, prepared.Summary);
        }
        catch (InvalidDataException error) { ShowStatus(error.Message); }
        catch (Exception error) when (IsFileError(error) || error is SqliteException
            or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus("Couldn’t verify this backup. Check storage and try again. Your diary hasn’t changed.");
        }
        finally
        {
            if (recoveryPassword != password) Array.Clear(password);
            SetBusy(false);
        }
    }

    private void ShowPreview(string fileName, AndroidBackupSummary summary)
    {
        Heading.Text = "Review backup";
        Instructions.IsVisible = false;
        ChooseButton.Text = "Choose another backup";
        RecoveryInfo.Text = recoveryPassword != null
            ? "Protected backup. If this device has diary data, its recovery copy will use the same password."
            : "Standard ZIP. If this device has diary data, save its unencrypted recovery ZIP in a private folder.";
        Status.IsVisible = false;
        FileName.Text = fileName;
        Created.Text = $"Saved {summary.CreatedAt.ToLocalTime():g}";
        DateRange.Text = (summary.FirstDay, summary.LastDay) switch
        {
            (DateOnly first, DateOnly last) when first == last => $"Diary date {first:D}",
            (DateOnly first, DateOnly last) => $"Diary dates {first:d} – {last:d}",
            _ => "No food diary entries in this backup."
        };

        var targets = summary.Targets;
        int targetCount = new[] { targets.Calories, targets.Protein, targets.Carbs, targets.Fat }.Count(target => target.HasValue);
        (string Label, string Value)[] rows =
        [
            ("Food diary entries", summary.Entries.ToString("N0")),
            ("Foods with personal portions, pins or collections", summary.FoodSettings.ToString("N0")),
            ("Daily targets", $"{targetCount} of 4"),
            ("Personal goals", summary.HasPersonalGoals ? "Included" : "None"),
            ("Health Advisor settings", summary.HasAdvisorSettings ? "Included" : "None"),
            ("Saved meals", summary.SavedMeals.ToString("N0")),
            ("Recipes", summary.Recipes.ToString("N0")),
            ("Favorite recipes", summary.RecipeFavorites.ToString("N0")),
            ("Recipe photos", summary.RecipePhotos.ToString("N0")),
            ("Biometric readings", summary.BiometricReadings.ToString("N0")),
            ("Recipe drafts", summary.RecipeDrafts.ToString("N0")),
            ("Remembered food matches", summary.RememberMatches ? summary.RecipeMatches.ToString("N0") : "Off"),
            ("Meal draft days", summary.DraftDays.ToString("N0")),
            ("Saved comparison days", summary.ComparisonDays.ToString("N0")),
            ("Personal nutrient targets", summary.NutrientGoals.ToString("N0")),
            ("Saved corrections", summary.CorrectionRules.ToString("N0")),
            ("Nutrition edit history", summary.CorrectionEdits.ToString("N0")),
            ("Shopping lists", summary.ShoppingLists.ToString("N0")),
            ("Pantry items", summary.PantryItems.ToString("N0")),
            ("Leftover batches", summary.Leftovers.ToString("N0")),
            ("Planned leftover portions", summary.PlannedLeftovers.ToString("N0")),
            ("Undo last plan log", summary.HasMealUndo ? "Available" : "None"),
            ("Last cook available to undo", summary.HasPantryCook ? "Yes" : "No"),
            ("Meal plan templates", summary.PlanTemplates.ToString("N0")),
            ("Barcode labels", summary.Products.ToString("N0")),
            ("Unfinished scan lists", summary.ScanLists.ToString("N0")),
            ("Remembered barcode portions", summary.BarcodeChoices.ToString("N0")),
            ("Open Food Facts labels", summary.OpenFoodFactsLabels.ToString("N0")),
            ("USDA Branded products", summary.BrandedProducts.ToString("N0")),
            ("Weight check-ins", summary.Weights.ToString("N0")),
            ("Activity check-ins", summary.Activities.ToString("N0")),
            ("With a connected workout", summary.LinkedWorkouts.ToString("N0")),
            ("Favorite activities", summary.ActivityFavorites.ToString("N0")),
            ("Water entries", summary.WaterEntries.ToString("N0")),
            ("Macro targets", summary.Split?.Summary ?? "Grams"),
            ("Target history", summary.PlanCount == 1 ? "1 saved plan" : $"{summary.PlanCount} saved plans"),
            ("Dated activity and sleep changes", summary.ActivityGoalChanges.ToString("N0")),
            ("Weekly workout goal changes", summary.WorkoutGoalChanges.ToString("N0")),
            ("Weeks with custom targets", summary.PlannedWeeks.ToString("N0")),
            ("Individual target days", summary.CustomTargetDays.ToString("N0")),
            ("Target templates", summary.TargetTemplates.ToString("N0")),
            ("Daily target updates", (summary.Adjustment ?? TargetAdjustmentMode.Fixed).Label() +
                (summary.HasTargetUpdate ? " · Undo available" : "")),
            ("Water unit", WaterMeasure.Names[(int)summary.Unit]),
            ("Daily water goal", summary.WaterGoal is int goal ? summary.Unit.Format(goal) : "None"),
            ("Diary notes", summary.DiaryNotes.ToString("N0")),
            ("Saved medications and supplements", summary.SavedMedications.ToString("N0")),
            ("Medication and supplement logs", summary.MedicationLogs.ToString("N0")),
            ("Health Schedule events", summary.HealthEvents.ToString("N0")),
            ("Lab results", summary.LabResults.ToString("N0")),
            ("Medication changes", summary.MedicationChanges.ToString("N0")),
            ("Health documents", summary.HealthDocuments.ToString("N0")),
            ("Body measurements", summary.HasBodyMeasurements ? "Included" : "None"),
            ("Problem foods", summary.ProblemFoods.ToString("N0"))
        ];
        PreviewRows.Children.Clear();
        PreviewRows.RowDefinitions.Clear();
        foreach (var (label, value) in rows)
        {
            int row = PreviewRows.RowDefinitions.Count;
            PreviewRows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            PreviewRows.Add(new Label { Text = label }, 0, row);
            PreviewRows.Add(new Label { Text = value, HorizontalTextAlignment = TextAlignment.End, FontAttributes = FontAttributes.Bold }, 1, row);
        }
        Review.IsVisible = true;
        ContinueButton.IsVisible = true;
        SemanticScreenReader.Default.Announce($"Backup ready to review. {summary.Entries:N0} food diary entries.");
    }

    private async void ContinueClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        if (restored is not null)
        {
            if (restored.LatestDiaryDay is DateOnly day)
                selectDay(day);
            await Navigation.PopAsync();
            return;
        }
        if (backup is not { } selected)
            return;

        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.ImportAndroid) ||
            busy || !IsTopPage || !ReferenceEquals(selected, backup)) return;
        SetBusy(true);
        bool recoverySaved = false;
        bool needsRecovery = false;
        try
        {
            needsRecovery = await Task.Run(diary.HasBackupData);
            if (!IsTopPage)
                return;
            bool confirmed = await DisplayAlertAsync("Restore this backup?",
                needsRecovery
                    ? "This replaces the diary and saved settings on this device. " + (recoveryPassword != null
                        ? "Save a recovery copy with the same password first."
                        : "Save an unencrypted recovery ZIP in a private folder first.")
                    : "Restore the diary and settings from this backup to this device?",
                needsRecovery ? "Save recovery copy" : "Restore", "Cancel");
            if (!confirmed || !IsTopPage)
                return;

            using var recovery = needsRecovery ? await ChooseRecoveryLocationAsync(recoveryPassword != null) : null;
            if (!IsTopPage || !PremiumAccess.Allows(PremiumFeature.ImportAndroid) ||
                needsRecovery && !PremiumAccess.Allows(PremiumFeature.ExportAndroid))
            {
                if (recovery is not null)
                    AndroidFileDocument.DiscardNewDocument(recovery);
                if (IsTopPage) ShowStatus("Restore canceled. Android backups require Premium.");
                return;
            }
            if (needsRecovery && recovery is null)
            {
                ShowStatus("Recovery save canceled. Restore canceled.");
                return;
            }

            ShowStatus(needsRecovery ? "Saving a recovery copy and restoring…" : "Restoring the backup…");
            string cache = FileSystem.CacheDirectory;
            await Task.Run(() => Restore(selected, cache, recovery, () => recoverySaved = true));
            RestoreCompleted?.Invoke();
            ShowResult(selected.Summary, recoverySaved);
            BackupReminders.Restored();
            try { await ReminderPreferences.RefreshAllAsync(); }
            catch (Exception error) when (IsFileError(error) || error is SqliteException or Java.Lang.RuntimeException)
            {
                ShowStatus("Restored. Review your reminder settings under Notifications.");
            }
        }
        catch (InvalidDataException error)
        {
            ShowStatus(error.Message + (recoverySaved ? " Your recovery copy was saved." : ""));
        }
        catch (SqliteException)
        {
            ShowStatus(recoverySaved ? "Restore could not be completed. Your recovery copy was saved."
                : "The diary could not be restored. Try again.");
        }
        catch (Exception error) when (IsFileError(error) || error is System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            ShowStatus(needsRecovery && !recoverySaved
                ? "The recovery copy could not be verified. Restore canceled. Check storage and try a private local folder."
                : "The restore could not be completed. Try again.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static Task<AndroidUri?> ChooseRecoveryLocationAsync(bool protect)
    {
        if (Platform.CurrentActivity is not MainActivity activity)
            throw new IOException("Could not open the Android file picker.");
        string timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        string extension = protect ? AndroidBackupFile.Extension : ".zip";
        return activity.CreateBackupDocumentAsync($"CalorieContext-Before-restore-{timestamp}{extension}");
    }

    private void Restore(PreparedAndroidBackup selected, string cache, AndroidUri? recovery, Action markRecoverySaved)
    {
        bool writingRecovery = false;
        try
        {
            diary.RestoreAndroidBackup(selected, cache, recovery is null ? null : archive =>
            {
                writingRecovery = true;
                AndroidFileDocument.SaveVerified(recovery, archive);
                markRecoverySaved();
            }, recoveryPassword);
        }
        finally
        {
            if (recovery is not null && !writingRecovery)
                AndroidFileDocument.DiscardNewDocument(recovery);
        }
    }

    private void ShowResult(AndroidBackupSummary summary, bool recoverySaved)
    {
        ClearBackup();
        restored = summary;
        Heading.Text = "Restore complete";
        ChooseButton.IsVisible = false;
        Review.IsVisible = false;
        Status.IsVisible = false;
        string restoredCount = summary.Entries == 1 ? "1 food entry" : $"{summary.Entries:N0} food entries";
        RestoreSummary.Text = summary.Entries == 0
            ? "Verified record counts. This backup contained no food entries."
            : $"Verified record counts, including {restoredCount}.\n{DateRange.Text}";
        RecoverySaved.IsVisible = recoverySaved;
        Result.IsVisible = true;
        ContinueButton.Text = restored.LatestDiaryDay is DateOnly day ? $"View {day:MMM d, yyyy} diary" : "Back to diary";
        _ = PreviewScroll.ScrollToAsync(0, 0, false);
        SemanticScreenReader.Default.Announce($"Restore complete. {RestoreSummary.Text}");
    }

    private void ClearBackup()
    {
        Password.Text = "";
        UnlockPanel.IsVisible = false;
        locked?.Dispose();
        locked = null;
        if (recoveryPassword != null) Array.Clear(recoveryPassword);
        recoveryPassword = null;
        backup?.Dispose();
        backup = null;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        ChooseButton.IsEnabled = !value;
        UnlockPanel.IsEnabled = !value;
        ContinueButton.IsEnabled = !value;
        Activity.IsVisible = value;
        Activity.IsRunning = value;
        NavigationPage.SetHasBackButton(this, !value);
    }

    private void ShowStatus(string message)
    {
        if (!IsTopPage)
            return;
        Status.Text = message;
        Status.IsVisible = true;
        if (Review.IsVisible) _ = PreviewScroll.ScrollToAsync(0, 0, false);
        SemanticScreenReader.Default.Announce(message);
    }

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or ActivityNotFoundException or Java.IO.IOException or Java.Lang.SecurityException;
}
