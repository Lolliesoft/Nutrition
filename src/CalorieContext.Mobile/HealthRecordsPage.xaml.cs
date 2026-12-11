using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class HealthRecordsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly activeDay;
    private IReadOnlyList<HealthLabResult> records = [];
    private IReadOnlyList<MedicationChange> medicationChanges = [];
    private DateOnly[] days = [];
    private bool opening;
    private bool updatingFilter;
    private bool loaded;
    private int loadVersion;

    internal HealthRecordsPage(DiaryStore diary, DateOnly activeDay)
    {
        this.diary = diary;
        this.activeDay = activeDay;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++loadVersion;
        loaded = false;
        try
        {
            var (results, changes) = await Task.Run(diary.ReadHealthRecords);
            if (request != loadVersion)
                return;
            var selected = SelectedDay;
            records = results;
            medicationChanges = changes;
            days = results.Select(item => item.Day).Distinct().ToArray();
            updatingFilter = true;
            DayFilter.ItemsSource = new[] { "All dates" }.Concat(days.Select(day => day.ToString("d"))).ToArray();
            DayFilter.SelectedIndex = selected is DateOnly day ? Array.IndexOf(days, day) + 1 : 0;
            updatingFilter = false;
            loaded = true;
            PreviewReport.IsEnabled = records.Count > 0;
            ShowResults();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request != loadVersion)
                return;
            loaded = false;
            PreviewReport.IsEnabled = false;
            Results.ItemsSource = Array.Empty<HealthLabResult>();
            Status.Text = "Lab results could not load. Reopen Health Records to try again.";
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private DateOnly? SelectedDay => DayFilter.SelectedIndex > 0 && DayFilter.SelectedIndex <= days.Length
        ? days[DayFilter.SelectedIndex - 1] : null;

    private void SearchChanged(object? sender, TextChangedEventArgs e) => ShowResults();
    private void DateFilterChanged(object? sender, EventArgs e) => ShowResults();

    private void ShowResults()
    {
        if (!loaded || updatingFilter)
            return;
        var date = SelectedDay;
        string search = Search.Text?.Trim() ?? "";
        Results.ItemsSource = records.Where(item => (date is null || item.Day == date)
            && item.Test.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Status.Text = records.Count == 0 ? "No lab results recorded." : "No results match this date or test.";
    }

    private async void AddClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new HealthLabEditorPage(diary, SelectedDay ?? activeDay, null));

    private async void AddPanelClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new HealthLabPanelPage(diary, SelectedDay ?? activeDay));

    private async void MedicationChangesClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new MedicationChangesPage(diary, SelectedDay ?? activeDay));

    private async void DocumentsClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new HealthDocumentsPage(diary, SelectedDay ?? activeDay));

    private async void ReportClicked(object? sender, EventArgs e)
    {
        if (loaded && records.Count > 0)
            await OpenPageAsync(() => new HealthLabReportPage(records, medicationChanges, SelectedDay, Search.Text));
    }

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: HealthLabResult record })
            await OpenPageAsync(() => new HealthLabEditorPage(diary, record.Day, record));
    }

    private async void TrendClicked(object? sender, EventArgs e)
    {
        if (loaded && sender is Button { CommandParameter: HealthLabResult record })
            await OpenPageAsync(() => new HealthLabTrendPage(records, record, medicationChanges));
    }

    private async Task OpenPageAsync(Func<ContentPage> createPage)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(createPage()); }
        finally { opening = false; }
    }
}
