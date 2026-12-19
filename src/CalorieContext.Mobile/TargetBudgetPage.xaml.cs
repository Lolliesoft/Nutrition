using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class TargetBudgetPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private ReviewPeriod period;
    private int version;
    private bool opening;

    internal TargetBudgetPage(DiaryStore diary, ReviewPeriod period, DailyNavigation navigation)
    {
        this.diary = diary;
        this.period = period;
        this.navigation = navigation;
        InitializeComponent();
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

    private async void Move(object? sender, EventArgs args)
    {
        var end = DiaryWeek.Shift(period.Last, sender == Previous ? -1 : 1);
        period = new(DiaryWeek.FirstDay(end), end);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        int request = ++version;
        var window = period;
        Dates.Text = window.Label;
        Previous.IsEnabled = window.First > DateOnly.MinValue;
        Next.IsEnabled = window.Last < DateOnly.MaxValue;
        Status.Text = "Loading week…";
        Status.IsVisible = true;
        Details.IsVisible = false;
        try
        {
            var data = await Task.Run(() => TargetPerformance.From(diary.ReadRecap(window)));
            if (version != request) return;
            ShowBudget(data.Budget);
            Metrics.Children.Clear();
            foreach (var metric in data.Comparisons) Metrics.Add(BuildCard(metric));
            Details.IsVisible = true;
            Status.IsVisible = false;
            await Scroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            if (request == version) Status.Text = "Couldn’t read this week. Try again.";
        }
    }

    private void ShowBudget(CalorieBudget budget)
    {
        static string Calories(double? value) => value is double kcal ? $"{kcal:#,##0.#} kcal" : "—";
        Target.Text = Calories(budget.Target);
        Logged.Text = Calories(budget.Logged);
        LoggedTitle.Text = budget.PartialDays > 0 ? "Known calories" : "Logged";
        Balance.Text = budget.Target == null ? "Set all seven targets" :
            budget.Balance is not double left ? "Incomplete entries" :
            $"{Calories(Math.Abs(left))} {(left < 0 ? "over" : period.Last < diary.PlanDay() ? "under" : "left")}";
        Bar.IsVisible = budget.Balance.HasValue;
        Bar.Progress = budget.Target is > 0 ? Math.Clamp((budget.Logged ?? 0) / budget.Target.Value, 0, 1) : 0;
        var coverage = $"{budget.LoggedDays}/7 days logged · {budget.TargetDays}/7 targets";
        if (budget.Target == null) coverage += "\nChoose dates in Progress → Targets to fill in the gaps.";
        if (budget.PartialDays > 0) coverage += "\nSome foods have no calorie value. The balance is unavailable.";
        Coverage.Text = coverage;
        Average.Text = budget.Average.Amount == null ? "No complete calorie entries yet." :
            $"{Calories(budget.Average.Amount)} · {budget.Average.Days}/7 days with complete values";
    }

    private Border BuildCard(TargetWeekMetric metric)
    {
        var row = metric.Row;
        var stack = new VerticalStackLayout { Spacing = 4 };
        var button = new Button { Padding = 0, FontSize = 16, BackgroundColor = Colors.Transparent,
            AutomationId = "TargetResult" + row.Name, LineBreakMode = LineBreakMode.WordWrap };
        button.SetDynamicResource(Button.TextColorProperty, "Accent");
        var daily = new VerticalStackLayout { Spacing = 2, IsVisible = false };
        void Title()
        {
            button.Text = $"{row.Name}   ·   {metric.Count}/7 days    {(daily.IsVisible ? "▴" : "▾")}";
            SemanticProperties.SetDescription(button, $"{row.Name}, {metric.Count} comparable days, " +
                (daily.IsVisible ? "collapse" : "expand"));
        }
        Title();
        button.Clicked += (_, _) =>
        {
            if (daily.Children.Count == 0)
            {
                daily.Add(Text("Logged / target · Tap a date to open the diary", 13));
                foreach (var cell in row.Cells)
                {
                    var link = new Button { Text = $"{cell.Day:ddd d}     {cell.Detail}", LineBreakMode = LineBreakMode.WordWrap,
                        FontSize = 14, Padding = new Thickness(3, 3), MinimumHeightRequest = 48 };
                    link.SetDynamicResource(Button.BackgroundColorProperty, "AccentSurface");
                    link.SetDynamicResource(Button.TextColorProperty, "Accent");
                    link.Clicked += async (_, _) =>
                    {
                        if (opening) return;
                        opening = true;
                        try { await navigation.OpenRecapDayAsync(this, cell.Day); }
                        finally { opening = false; }
                    };
                    daily.Add(link);
                }
            }
            daily.IsVisible = !daily.IsVisible;
            Title();
        };
        stack.Add(button);
        if (metric.Count > 0)
        {
            var values = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
                RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) }, RowSpacing = 2, ColumnSpacing = 6 };
            values.Add(Text("Avg. logged", 13), 0, 0);
            values.Add(Text("Avg. target", 13), 1, 0);
            values.Add(Text(metric.Format(metric.LoggedMean), 17, true), 0, 1);
            values.Add(Text(metric.Format(metric.TargetMean), 17, true), 1, 1);
            stack.Add(values);
            string direction = row.Name == "Calories" ? "at or below" : "at or above";
            stack.Add(Text($"{metric.Difference(metric.LoggedMean, metric.TargetMean)} · {metric.Met}/{metric.Count} {direction} target", 13));
        }
        else stack.Add(Text("No comparable days yet.", 14));
        stack.Add(daily);
        return new Border { Style = (Style)Application.Current!.Resources["ReviewCard"], Content = stack };
    }

    private static Label Text(string text, int size, bool bold = false) =>
        new() { Text = text, FontSize = size, FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None };
}
