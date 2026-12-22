using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealPlanWeekRow(DateOnly Day, string Date, string Amount, string Meals, double Fraction, string? Balance)
{
    public bool HasBalance => Balance is not null;
}

public partial class MealPlanWeekPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly Action<DateOnly> selectDiaryDay;
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    private DateOnly focusedDate;
    private MealPlanWeek week;
    private IReadOnlyList<MealPlanWeekDay> days = [];
    private PlanMetric metric = PlanMetric.Calories;
    private bool opening;
    private int loadVersion;

    internal MealPlanWeekPage(DiaryStore diary, FoodCatalog catalog, DateOnly day, Action<DateOnly> selectDiaryDay)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.selectDiaryDay = selectDiaryDay;
        InitializeComponent();
        Calories.CommandParameter = PlanMetric.Calories;
        Protein.CommandParameter = PlanMetric.Protein;
        Carbs.CommandParameter = PlanMetric.Carbs;
        Fat.CommandParameter = PlanMetric.Fat;
        SelectWeek(day);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadWeekAsync();
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private void SelectWeek(DateOnly date)
    {
        focusedDate = date;
        PlanMyDay.Text = $"Plan my day · {date:ddd, MMM d}";
        week = MealPlanWeek.Containing(date, culture.DateTimeFormat.FirstDayOfWeek);
        RangeButton.Text = week.First.Year == week.Last.Year ? $"{week.DateRange}  ▾"
            : $"{week.First:MMM d, yyyy} –\n{week.Last:MMM d, yyyy}  ▾";
        SemanticProperties.SetDescription(RangeButton, $"Choose plan week, {week.First:D} through {week.Last:D}");
        PreviousWeek.IsEnabled = week.First > DateOnly.MinValue;
        NextWeek.IsEnabled = week.Last < DateOnly.MaxValue;
    }

    private async Task LoadWeekAsync()
    {
        var requestedWeek = week;
        int request = ++loadVersion;
        days = [];
        SwapMessage.IsVisible = SwapMeal.IsVisible = false;
        Overview.IsVisible = false;
        WeekDays.ItemsSource = null;
        ShowStatus("Loading plans…");
        try
        {
            var snapshot = await Task.Run(() => diary.ReadMealPlanWeek(requestedWeek));
            if (request != loadVersion)
                return;

            days = snapshot;
            var drafts = days.SelectMany(d => d.Draft).ToArray();
            SwapMessage.ShowPlan(diary, drafts, LoadWeekAsync);
            var meals = PlannedMeal.Groups(drafts);
            SwapMeal.IsVisible = meals.Length > 0;
            ImproveWeek.IsVisible = meals.Any(m => m.Day >= DailyNavigation.Today);
            BalanceDay.IsVisible = ImproveWeek.IsVisible;
            Grid.SetColumn(ComparePlans, BalanceDay.IsVisible ? 1 : 0);
            Grid.SetColumnSpan(ComparePlans, BalanceDay.IsVisible ? 1 : 2);
            Grid.SetColumnSpan(PlanWeek, ImproveWeek.IsVisible ? 1 : 2);
            ShowMetric();
            ShowStatus(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == loadVersion)
                ShowStatus("This week could not load. Choose the week again to retry.");
        }
    }

    private void MetricClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: PlanMetric selected } && selected != metric)
        {
            metric = selected;
            ShowMetric();
        }
    }

    private void ShowMetric()
    {
        foreach (var button in Metrics.Children.OfType<Button>())
        {
            bool active = ReferenceEquals(button.CommandParameter, metric);
            button.SetDynamicResource(BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, active ? $"{button.Text}, selected" : button.Text);
        }
        if (days.Count == 0)
            return;

        var average = metric.Average(days);
        var reference = metric.Read(days[0].Projection);
        Average.Text = average.Amount is double amount ? metric.Format(amount) : "—";
        Targets.Text = reference.HasTarget ? "Edit targets" : "Set targets";
        Target.Text = reference.HasTarget ? $"Daily target · {metric.Format(reference.Target!.Value)}"
            : "Daily target not set";
        Coverage.Text = $"Logged + draft foods · {average.Days} of {days.Count} days with complete data";
        SemanticProperties.SetDescription(Coverage,
            $"Average includes only days with food and complete {metric.Name.ToLowerInvariant()} data. {Coverage.Text}");
        Overview.IsVisible = true;
        WeekDays.ItemsSource = days.Select(CreateRow).ToArray();
    }

    private async void TargetsClicked(object? sender, EventArgs e)
    {
        if (days.Count > 0)
            await OpenPageAsync(() => new DailyTargetsPage(diary, diary.ReadProfileSettings()));
    }

    private MealPlanWeekRow CreateRow(MealPlanWeekDay day)
    {
        var progress = metric.Read(day.Projection);
        bool empty = progress.Logged.EntryCount == 0;
        var planned = day.Draft.ToLookup(entry => entry.Meal, StringComparer.Ordinal);
        var meals = DiaryEntry.MealChoices(day.Draft).Where(planned.Contains).Select(meal =>
        {
            var foods = planned[meal];
            int more = foods.Count() - 1;
            string label = $"{meal} · {foods.First().Name}";
            return more == 0 ? label : $"{label} +{more:N0}";
        });
        string preview = empty ? "No foods yet" : day.Draft.Count == 0 ? "Logged foods only" : string.Join("  •  ", meals);
        if (day.Draft.Any(entry => entry.HasLeftover))
            preview = $"Leftovers reserved · {preview}";
        if (!progress.Logged.IsComplete)
            preview = $"{progress.Logged.KnownEntries} of {progress.Logged.EntryCount} with data · {preview}";
        return new(day.Day, day.Day.ToString("ddd, MMM d", culture), metric.ProjectedAmount(progress.Logged),
            preview, progress.Fraction ?? 0, empty ? null : metric.BalanceText(progress));
    }

    private async void PreviousWeekClicked(object? sender, EventArgs e)
    {
        if (opening || week.First == DateOnly.MinValue)
            return;
        SelectWeek(week.First.AddDays(-1));
        await LoadWeekAsync();
    }

    private async void NextWeekClicked(object? sender, EventArgs e)
    {
        if (opening || week.Last == DateOnly.MaxValue)
            return;
        SelectWeek(week.Last.AddDays(1));
        await LoadWeekAsync();
    }

    private async void CalendarClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new DiaryCalendarPage(diary, focusedDate, SelectWeek, CalendarMode.Plan));

    private async void SwapMealClicked(object? sender, EventArgs e)
    {
        var meals = PlannedMeal.Groups(days.SelectMany(d => d.Draft));
        if (meals.Length > 0) await OpenPageAsync(() => new MealAlternativesPage(diary, meals, focusedDate));
    }

    private async void PrepClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new PrepWeekPage(diary, week));

    private async void SmartWeekClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SmartWeekPage(diary, catalog, week, focusedDate));

    private async void ImproveWeekClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new WeeklyReviewPage(diary, week));

    private async void CompareClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new PlanComparisonPage(diary, week));

    private async void BalanceClicked(object? sender, EventArgs e)
    {
        var dates = days.Where(d => d.Day >= DailyNavigation.Today && PlannedMeal.Groups(d.Draft).Length > 0)
            .ToDictionary(d => d.Day.ToString("ddd, MMM d"), d => d.Day);
        if (dates.Count == 0) return;
        var chosen = dates.Count == 1 ? dates.Keys.First() :
            await DisplayActionSheetAsync("Balance which day?", "Cancel", null, dates.Keys.ToArray());
        if (chosen != null && dates.TryGetValue(chosen, out var day))
            await OpenPageAsync(() => new DailyBalancePage(diary, day));
    }

    private async void SmartDayClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new SmartPlanPage(diary, catalog, focusedDate));

    private async void ShoppingListClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new ShoppingListPage(diary, catalog, focusedDate));

    private async void ReuseClicked(object? sender, EventArgs e) =>
        await OpenPageAsync(() => new ReusePlanPage(diary, focusedDate, true, SelectWeek));

    private async void DaySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not MealPlanWeekRow row)
            return;
        WeekDays.SelectedItem = null;
        SelectWeek(row.Day);
        await OpenPageAsync(() => new MealPlanPage(diary, catalog, row.Day, selectDiaryDay, SelectWeek));
    }

    private async Task OpenPageAsync(Func<ContentPage> createPage)
    {
        if (opening || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this) ||
            !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals))
            return;
        opening = true;
        try { await Navigation.PushAsync(createPage()); }
        finally { opening = false; }
    }

    private void ShowStatus(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text is not null;
    }
}
