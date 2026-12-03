using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthHistoryWindow : Window
{
    private readonly Store store;
    private readonly DateOnly end;
    private readonly IReadOnlyDictionary<DateOnly, HealthDiaryDay> diary;
    internal DateOnly? OpenDiaryDate { get; private set; }

    internal HealthHistoryWindow(Window owner, Store store, DateOnly end, IReadOnlyDictionary<DateOnly, HealthDiaryDay> diary, int period)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        this.store = store;
        this.end = end;
        this.diary = diary;
        HistoryPeriod.ItemsSource = new[] { 7, 14, 30, 90 };
        HistoryPeriod.SelectedItem = period;
    }

    private void HistoryPeriod_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryPeriod.SelectedItem is not int days) return;
        var selected = (HistoryDays.SelectedItem as HistoryRow)?.Date ?? end;
        var range = ReportRange.EndingOn(end, days);
        var rows = Enumerable.Range(0, range.Days).Select(range.DateAt).Reverse()
            .Select(date => new HistoryRow(date, diary.GetValueOrDefault(date))).ToArray();
        HistoryDays.ItemsSource = rows;
        HistoryDays.SelectedItem = rows.FirstOrDefault(row => row.Date == selected) ?? rows[0];
    }

    private void HistoryDay_Changed(object sender, SelectionChangedEventArgs e)
    {
        var row = HistoryDays.SelectedItem as HistoryRow;
        HistoryOpenDayButton.IsEnabled = AddLabButton.IsEnabled = row is not null;
        HistoryDate.Text = row?.DateLabel ?? "";
        CheckInNote.Text = row?.Day?.CheckIn?.Note ?? "";
        var foods = row?.Day?.Foods;
        HistoryFoods.ItemsSource = foods;
        EmptyFoods.Visibility = foods is { Count: > 0 } ? Visibility.Collapsed : Visibility.Visible;
        HistoryLabs.ItemsSource = row is null ? null : store.LabResults(row.Date);
        EditLabButton.IsEnabled = RemoveLabButton.IsEnabled = false;
    }

    private void Lab_Changed(object sender, SelectionChangedEventArgs e) =>
        EditLabButton.IsEnabled = RemoveLabButton.IsEnabled = HistoryLabs.SelectedItem is LabResult;

    private void AddLab_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryDays.SelectedItem is HistoryRow row) EditLab(new(0, row.Date, "", "", "", ""));
    }

    private void EditLab_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryLabs.SelectedItem is LabResult lab) EditLab(lab);
    }

    private void EditLab(LabResult lab)
    {
        if (HealthRecordEdit.Lab(this, store, lab, canChangeDate: false) is long id)
            RefreshLabs(lab.Date, id);
    }

    private void RemoveLab_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryLabs.SelectedItem is not LabResult lab ||
            !HealthRecordEdit.ConfirmRemoval(this, $"{lab.Test} from {lab.Date:d}")) return;
        try
        {
            store.RemoveLabResult(lab);
            RefreshLabs(lab.Date);
        }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex))
        {
            MessageBox.Show(this, ex.Message, "Lab result", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LabTrends_Click(object sender, RoutedEventArgs e)
    {
        var date = (HistoryDays.SelectedItem as HistoryRow)?.Date ?? end;
        var lab = HistoryLabs.SelectedItem as LabResult;
        new HealthRecordsWindow(this, store, date, lab).ShowDialog();
        RefreshLabs(date, lab?.Id);
    }

    private void RefreshLabs(DateOnly date, long? selectId = null)
    {
        try
        {
            var results = store.LabResults(date);
            HistoryLabs.ItemsSource = results;
            HistoryLabs.SelectedItem = results.FirstOrDefault(result => result.Id == selectId);
        }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex))
        {
            MessageBox.Show(this, ex.Message, "Lab results", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenDay_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryDays.SelectedItem is not HistoryRow row) return;
        OpenDiaryDate = row.Date;
        DialogResult = true;
    }

    private sealed record HistoryRow(DateOnly Date, HealthDiaryDay? Day)
    {
        public string DateLabel => $"{Date:ddd, MMM d, yyyy}";
        public int FoodCount => Day?.Foods.Count ?? 0;
        public string Fatigue => Day?.CheckIn?.Fatigue?.ToString() ?? "—";
        public string JointSymptoms => Day?.CheckIn?.JointSymptoms?.ToString() ?? "—";
    }
}
