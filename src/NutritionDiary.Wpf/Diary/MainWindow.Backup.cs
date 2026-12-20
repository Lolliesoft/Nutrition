using System.IO;
using System.Windows;
using CalorieContext.Core;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

public partial class MainWindow
{
    private SharedDiaryUpdateCheck? sharedDiaryCheck;
    private SharedDiaryNotice sharedDiaryNotice;
    private bool sharedDiaryFolderOpen;

    private void BackupRestore_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new BackupRestoreWindow(this, S.LocalPath);
        if (dialog.ShowDialog() != true || dialog.RestoreSelection is not { } backup) return;

        ((App)Application.Current).BackupToRestore = backup;
        Application.Current.Shutdown();
    });

    private void ImportAndroidDiary_Click(object sender, RoutedEventArgs e) => ImportDiary(encrypted: false);

    private void ImportEncryptedDiary_Click(object sender, RoutedEventArgs e) => ImportDiary(encrypted: true);

    private string SharedDiarySettingsFile => Path.Combine(Path.GetDirectoryName(S.LocalPath)!, "shared-diary-folder.json");

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        RefreshSharedDiaryNotice();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        sharedDiaryCheck?.Cancel();
        base.OnDeactivated(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        sharedDiaryCheck?.Cancel();
        base.OnClosed(e);
    }

    private void RefreshSharedDiaryNotice()
    {
        if (!ready || !IsActive || sharedDiaryFolderOpen)
            return;

        if (sharedDiaryCheck is null)
        {
            string settings = SharedDiarySettingsFile;
            var importer = S.CreateAndroidDiaryImporter();
            sharedDiaryCheck = new(token => SharedDiaryFolderWindow.CheckForUpdates(settings, importer, token), ShowSharedDiaryNotice);
        }
        _ = sharedDiaryCheck.RefreshAsync();
    }

    private void ShowSharedDiaryNotice(SharedDiaryCheckResult result)
    {
        var notice = result.Notice;
        sharedDiaryNotice = notice;
        SharedDiaryNoticeButton.Visibility = notice == SharedDiaryNotice.None ? Visibility.Collapsed : Visibility.Visible;
        SharedDiaryNoticeButton.Content = notice == SharedDiaryNotice.UpdateAvailable
            ? SharedDiaryUpdateCheck.PendingLabel(result.PendingCount) : SharedDiaryUpdateCheck.ReconnectLabel;
        SharedDiaryNoticeButton.ToolTip = notice == SharedDiaryNotice.UpdateAvailable
            ? "Open the shared diary inbox" : SharedDiaryUpdateCheck.FolderUnavailable;
        System.Windows.Automation.AutomationProperties.SetHelpText(SharedDiaryNoticeButton, (string)SharedDiaryNoticeButton.ToolTip);
    }

    private void SharedDiaryFolder_Click(object sender, RoutedEventArgs e) => OpenSharedDiaryFolder(SharedDiaryNotice.None);

    private void SharedDiaryNotice_Click(object sender, RoutedEventArgs e) => OpenSharedDiaryFolder(sharedDiaryNotice);

    private void OpenSharedDiaryFolder(SharedDiaryNotice notice) => Run(() =>
    {
        if (!ready || sharedDiaryFolderOpen)
            return;
        sharedDiaryFolderOpen = true;
        sharedDiaryCheck?.Cancel();
        ShowSharedDiaryNotice(default);
        try
        {
            var selectedDay = DateOnly.FromDateTime(Day.SelectedDate ?? DateTime.Today);
            var window = new SharedDiaryFolderWindow(this, S.CreateAndroidDiaryImporter(), selectedDay, SharedDiarySettingsFile,
                result => Run(() => PresentDiaryImport(result)), notice);
            window.ShowDialog();
        }
        finally
        {
            sharedDiaryFolderOpen = false;
            RefreshSharedDiaryNotice();
        }
    });

    private void ExportEncryptedDiary_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!ready) return;
        var selectedDay = DateOnly.FromDateTime(Day.SelectedDate ?? DateTime.Today);
        var dialog = new EncryptedDiaryExportWindow(this, S.CreateAndroidDiaryImporter(), selectedDay);
        if (dialog.ShowDialog() == true)
            Status.Text = $"Saved {dialog.SavedContents} in the encrypted diary file.";
    });

    private void ImportDiary(bool encrypted) => Run(() =>
    {
        if (!ready) return;
        var picker = new OpenFileDialog
        {
            Title = encrypted ? "Open encrypted diary file" : "Open Android diary file",
            Filter = encrypted ? "CalorieContext encrypted diary (*.ccdiary)|*.ccdiary" : "CalorieContext Android diary (*.json)|*.json",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return;
        var dialog = new AndroidDiaryImportWindow(this, S.CreateAndroidDiaryImporter(), picker.FileName, encrypted);
        if (dialog.ShowDialog() == true) PresentDiaryImport(dialog.Result);
    });

    private void PresentDiaryImport(AndroidDiaryImportResult result)
    {
        if (result.LatestDiaryDay is DateOnly latest)
        {
            DiaryTabs.SelectedIndex = 0;
            Day.SelectedDate = latest.ToDateTime(TimeOnly.MinValue);
            RefreshDay();
        }
        else if (result.TargetsUpdated > 0 || result.Calendar.Applied > 0)
            RefreshTargets();
        if (result.CustomFoods.LibraryChanged && Library == "food")
            Search();
        if (result.SavedMeals.LibraryChanged && libraryMode == SavedMealsLibrary)
            RefreshSavedMeals();
        string summary = result.Added > 0 ? $"Imported {result.Added:N0} Android diary {(result.Added == 1 ? "entry" : "entries")}. " : "";
        if (result.Updated > 0)
            summary += $"Updated {result.Updated:N0} diary {(result.Updated == 1 ? "entry" : "entries")} from Android. ";
        if (result.KeptWindows > 0)
            summary += $"Kept {result.KeptWindows:N0} Windows {(result.KeptWindows == 1 ? "entry" : "entries")}. ";
        if (result.Linked > 0)
            summary += $"Linked {result.Linked:N0} existing {(result.Linked == 1 ? "entry" : "entries")} to Android for future backups. ";
        int otherMatches = result.AlreadyInWindows - result.Linked;
        if (result.Added > 0 || (result.Linked > 0 && otherMatches > 0))
            summary += $"{otherMatches:N0} already in Windows. ";
        if (result.WaterUpdated > 0)
            summary += $"Updated water for {result.WaterUpdated:N0} {(result.WaterUpdated == 1 ? "day" : "days")}. ";
        if (result.WaterKept > 0)
            summary += $"Kept Windows water totals for {result.WaterKept:N0} {(result.WaterKept == 1 ? "day" : "days")}. ";
        if (result.NotesUpdated > 0)
            summary += $"Updated diary notes for {result.NotesUpdated:N0} {(result.NotesUpdated == 1 ? "day" : "days")}. ";
        if (result.NotesKept > 0)
            summary += $"Kept Windows diary notes for {result.NotesKept:N0} {(result.NotesKept == 1 ? "day" : "days")}. ";
        if (result.WeightsUpdated > 0)
            summary += $"Updated weight check-ins for {result.WeightsUpdated:N0} {(result.WeightsUpdated == 1 ? "day" : "days")}. ";
        if (result.WeightsKept > 0)
            summary += $"Kept Windows weight check-ins for {result.WeightsKept:N0} {(result.WeightsKept == 1 ? "day" : "days")}. ";
        if (result.ActivitiesUpdated > 0)
            summary += $"Updated {result.ActivitiesUpdated:N0} {(result.ActivitiesUpdated == 1 ? "activity" : "activities")}. ";
        if (result.ActivitiesKept > 0)
            summary += $"Kept Windows for {result.ActivitiesKept:N0} {(result.ActivitiesKept == 1 ? "activity" : "activities")}. ";
        if (result.TargetsUpdated > 0)
            summary += $"Updated {result.TargetsUpdated:N0} daily {(result.TargetsUpdated == 1 ? "target" : "targets")}. ";
        if (result.TargetsKept > 0)
            summary += $"Kept {result.TargetsKept:N0} Windows {(result.TargetsKept == 1 ? "target" : "targets")}. ";
        if (result.CustomFoods.Summary is { Length: > 0 } customFoods)
            summary += customFoods.Replace('\n', ' ') + " ";
        if (result.SavedMeals.Summary is { Length: > 0 } savedMeals)
            summary += savedMeals.Replace('\n', ' ') + " ";
        if (result.Calendar.Summary.Length > 0) summary += result.Calendar.Summary + " ";
        if (result.MealDrafts.Summary is { Length: > 0 } mealDrafts)
            summary += mealDrafts.Replace('\n', ' ') + " ";
        Status.Text = summary.Length == 0 ? "The selected food entries are already in Windows." : summary.TrimEnd();
    }
}
