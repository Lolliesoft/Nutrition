using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class TargetTrendsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private DateOnly end;
    private int weeks = 4;
    private int version;
    private bool opening;
    private TargetPerformance[] history = [];

    internal TargetTrendsPage(DiaryStore diary, DateOnly end, DailyNavigation navigation)
    {
        this.diary = diary;
        this.navigation = navigation;
        this.end = end;
        InitializeComponent();
        Metric.SelectedIndexChanged += (_, _) => Render();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    private async void Shift(object? sender, EventArgs args)
    {
        end = DiaryWeek.Shift(end, sender == Prev ? -1 : 1);
        await LoadAsync();
    }

    private async void ChooseSpan(object? sender, EventArgs args)
    {
        weeks = sender == Four ? 4 : sender == Eight ? 8 : 12;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        int request = ++version;
        int span = weeks;
        var last = end = DateOnly.FromDayNumber(Math.Max(weeks * 7 - 1, end.DayNumber));
        var period = new ReviewPeriod(last.AddDays(1 - weeks * 7), last);
        Range.Text = period.Label;
        Prev.IsEnabled = period.First.DayNumber >= 7;
        Later.IsEnabled = last.DayNumber <= DateOnly.MaxValue.DayNumber - 7;
        foreach (var (button, count) in new[] { (Four, 4), (Eight, 8), (Twelve, 12) })
        {
            button.SetDynamicResource(Button.BackgroundColorProperty, weeks == count ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, weeks == count ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (weeks == count ? ", selected" : ""));
        }
        Details.IsVisible = false;
        Status.IsVisible = true;
        Status.Text = "Loading trends…";
        try
        {
            var result = await Task.Run(() => diary.ReadTargetHistory(last, span));
            if (version != request) return;
            history = result;
            if (Metric.ItemsSource == null)
            {
                Metric.ItemsSource = result[0].Comparisons.Select(m => m.Row.Name).ToArray();
                Metric.SelectedIndex = 0;
            }
            else Render();
            Status.IsVisible = false;
            Details.IsVisible = true;
            await Scroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        {
            if (version == request) Status.Text = "Couldn’t read trends. Pick a range to try again.";
        }
    }

    private void Render()
    {
        int index = Metric.SelectedIndex;
        if (index < 0 || history.Length == 0) return;
        var series = history.Select(w => w.Comparisons[index]).ToArray();
        int total = series.Sum(s => s.Count), met = series.Sum(s => s.Met);
        string direction = series[0].Row.Name == "Calories" ? "at or below" : "at or above";
        Percent.Text = total > 0 ? $"{100d * met / total:0.#}%" : "—";
        Summary.Text = total > 0 ? $"{met} of {total} days {direction} target" : "No comparable days";
        Coverage.Text = $"{total} of {series.Length * 7} days with a target and complete data";
        Bars.Children.Clear();
        foreach (var week in history.Reverse())
        {
            var stat = week.Comparisons[index];
            var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
                ColumnSpacing = 9, Padding = new Thickness(7, 0), MinimumHeightRequest = 48 };
            var date = new Label { Text = week.Period.Last.ToString("MMM d"), FontSize = 14, MinimumWidthRequest = 53,
                VerticalOptions = LayoutOptions.Center, InputTransparent = true };
            var track = new ProgressBar { Progress = stat.Count == 0 ? 0 : (double)stat.Met / stat.Count,
                HeightRequest = 10, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
            track.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
            track.SetDynamicResource(ProgressBar.BackgroundColorProperty, "AccentSurface");
            var fraction = new Label { Text = stat.Count == 0 ? "—  ›" : $"{stat.Met}/{stat.Count}  ›",
                MinimumWidthRequest = 44, HorizontalTextAlignment = TextAlignment.End, InputTransparent = true,
                VerticalOptions = LayoutOptions.Center, FontSize = 14, FontAttributes = FontAttributes.Bold };
            fraction.SetDynamicResource(Label.TextColorProperty, "Accent");
            row.Add(date);
            row.Add(track, 1);
            row.Add(fraction, 2);
            var link = new Button { BackgroundColor = Colors.Transparent, AutomationId = $"TrendWeek{week.Period.Last:yyyyMMdd}" };
            SemanticProperties.SetDescription(link, week.Period.Label + ", " +
                (stat.Count == 0 ? "no comparable days" : $"{stat.Met} of {stat.Count} days {direction} target") + ", open week");
            link.Clicked += async (_, _) =>
            {
                if (opening) return;
                opening = true;
                try { await Navigation.PushAsync(new TargetBudgetPage(diary, week.Period, navigation)); }
                finally { opening = false; }
            };
            row.Add(link);
            Grid.SetColumnSpan(link, 3);
            Bars.Add(row);
        }
    }
}
