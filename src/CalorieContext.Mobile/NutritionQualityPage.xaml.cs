using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class NutritionQualityPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly DateOnly end;
    private static readonly int[] Days = [1, 7, 14, 28];
    private NutritionQuality? data;
    private QualityMetric[] rows = [];
    private DiaryNutrient? selected;
    private FoodSwapUndo? previous, undo;
    private long? reviewing;
    private int revision;
    private bool busy;

    internal NutritionQualityPage(DiaryStore diary, FoodCatalog catalog, DateOnly end)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.end = end;
        InitializeComponent();
        Period.ItemsSource = new[] { "Day", "7 days", "14 days", "28 days" };
        Period.SelectedIndex = 1;
        Period.SelectedIndexChanged += async (_, _) => await RefreshAsync();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (reviewing != null && diary.LastSwap is { } action && !ReferenceEquals(previous, action)
            && action.Before.Id == reviewing && action.Destination == EntryDestination.Diary)
            undo = action;
        reviewing = null;
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (Period.SelectedIndex < 0) return;
        int id = ++revision, days = Days[Period.SelectedIndex];
        data = null;
        Gaps.IsVisible = Metrics.IsVisible = Back.IsVisible = UndoBanner.IsVisible = false;
        Notice.Text = "Checking food entries…";
        try
        {
            var result = await Task.Run(() =>
            {
                var period = diary.ReadNutritionQuality(end, days);
                return (period, metrics: period.Coverage());
            });
            if (id != revision) return;
            data = result.period;
            rows = result.metrics;
            Dates.Text = days == 1 ? $"{end:D}" : $"{data.From:MMM d} – {end:MMM d, yyyy}";
            Summary.Text = $"{rows.Count(r => r.Reported == r.Total)} of {rows.Length} nutrients fully reported";
            UndoBanner.IsVisible = undo != null && ReferenceEquals(undo, diary.LastSwap);
            Metrics.ItemsSource = rows;
            Show(selected);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (id == revision) Notice.Text = "Unable to read foods. Reopen data quality to try again.";
        }
    }

    private void Show(DiaryNutrient? field)
    {
        if (data == null) return;
        selected = field;
        Back.IsVisible = field != null;
        Gaps.IsVisible = Metrics.IsVisible = false;
        if (data.Entries.Count == 0)
        {
            Notice.Text = "No logged foods in this period. Try another range.";
            return;
        }
        if (field == null)
        {
            Notice.Text = $"{data.Entries.Count:N0} food entries · {rows[0].Days} days with food";
            Metrics.IsVisible = true;
            return;
        }
        var row = rows.Single(r => r.Field == field);
        Notice.Text = $"{field.Name} · {row.Coverage} · {row.Dates}";
        var gaps = data.Gaps(field);
        Missing.Text = gaps.Length == 0 ? "All entries report this nutrient" :
            $"{gaps.Length:N0} {(gaps.Length == 1 ? "entry" : "entries")} missing {field.Name.ToLowerInvariant()}";
        Gaps.ItemsSource = gaps;
        Gaps.IsVisible = true;
    }

    private void OpenMetric(object? sender, TappedEventArgs e) => Show((e.Parameter as QualityMetric)?.Field);
    private void MetricClicked(object? sender, EventArgs e) => Show(((sender as Button)?.CommandParameter as QualityMetric)?.Field);
    private void BackClicked(object? sender, EventArgs e) => Show(null);

    protected override bool OnBackButtonPressed()
    {
        if (selected == null) return base.OnBackButtonPressed();
        Show(null);
        return true;
    }

    private async void AlternativesClicked(object? sender, EventArgs e)
    {
        if (busy || selected == null || sender is not Button { CommandParameter: QualityGap gap }) return;
        busy = true;
        previous = diary.LastSwap;
        reviewing = gap.Entry.Id;
        try
        {
            await Navigation.PushAsync(new FoodSwapPage(diary, catalog, new(gap.Entry, EntryDestination.Diary),
                missing: selected));
        }
        finally { busy = false; }
    }

    private async void UndoClicked(object? sender, EventArgs e)
    {
        if (busy || undo is not { } action) return;
        busy = true;
        try
        {
            bool done = await Task.Run(() => diary.TryUndoSwap(action));
            undo = null;
            await RefreshAsync();
            if (!done) Notice.Text = "This entry changed. The swap could not be undone.";
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Notice.Text = "Couldn’t undo the change. Reopen your diary to check the entry.";
        }
        finally { busy = false; }
    }
}
