using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class BalanceFood(DiaryEntry food)
{
    public string Name => $"{food.Name} · {food.PortionDescription ?? food.Energy}";
    internal long Id => food.Id;
    public bool Keep { get; set; }
}

internal sealed class BalanceSlot(PlannedMeal meal)
{
    public string Name => meal.Meal;
    public BalanceFood[] Foods { get; } = meal.Foods.Select(f => new BalanceFood(f)).ToArray();
    public bool Keep { get; set; }
}

internal sealed class BalanceOption(WeekSuggestion pick)
{
    internal WeekSuggestion Pick => pick;
    public bool Include { get; set; } = true;
    public string Title => $"{pick.Meal.Meal} · {(pick.IsAdjustment ? "Portions" : "Swap")}";
    public string Change => pick.IsAdjustment ? pick.Choice.Portion :
        $"{pick.Meal.Summary} → {pick.Choice.Name}\n{pick.Choice.Portion}\n" +
        string.Join(" · ", pick.Choice.Ingredients.Select(f => f.Name));
    public string Difference => $"{Nutrition.FormatCalories(pick.Meal.Total.Calories)} → " +
        Nutrition.FormatCalories(Recipe.TotalOf(pick.Choice.Foods, f => f.Nutrition).Calories);
    public string? Warning => pick.Warning;
    public bool Warn => pick.HasWarning;
}

public partial class DailyBalancePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private CancellationTokenSource lifetime = new();
    private WeeklyImprovements? source;
    private BalanceSlot[] slots = [];
    private BalanceOption[] options = [];
    private DailyBalance? balance;
    private BalancePreview? preview;
    private bool busy;
    private int revision;

    internal DailyBalancePage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        InitializeComponent();
        DateHeading.Text = day.ToString("dddd, MMM d");
        FocusChoice.ItemsSource = WeeklyReviewPage.FocusOptions;
        Method.ItemsSource = new[] { "Portions and swaps", "Adjust portions only", "Swap meals only" };
        Method.SelectedIndex = FocusChoice.SelectedIndex = 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (lifetime.IsCancellationRequested) lifetime = new();
        if (source != null) return;
        var token = lifetime.Token;
        var today = DailyNavigation.Today;
        try
        {
            var review = await Task.Run(() => diary.ReadWeeklyImprovements(MealPlanWeek.Containing(day),
                today, WeekFocus.Balanced, WeekMethod.Balanced));
            if (token.IsCancellationRequested) return;
            var meals = DailyBalance.InMealOrder(review?.Days.Single(d => d.Day == day).Draft ?? []);
            if (review == null || day < today || meals.Length == 0)
            {
                Message("Plan a meal for today or later. Reserved leftovers stay as planned.");
                return;
            }
            source = review;
            slots = meals.Select(m => new BalanceSlot(m)).ToArray();
            BindableLayout.SetItemsSource(Locks, slots);
            Configure();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Message("Couldn’t load the plan. Reopen this day to try again.");
        }
    }

    protected override void OnDisappearing()
    {
        lifetime.Cancel();
        base.OnDisappearing();
    }

    private void Configure()
    {
        revision++;
        balance = null;
        preview = null;
        var plan = source!.Days.Single(d => d.Day == day).Plan;
        var energy = plan.Project().Calories;
        Energy.Text = PlanMetric.Calories.ProjectedAmount(energy.Logged) + " projected";
        Context.Text = $"{plan.Logged.Count} logged · {plan.Draft.Count} planned" +
            (energy.Target is double kcal ? $" · Target {Nutrition.FormatCalories(kcal)}" : "");
        Review.IsVisible = false;
        Setup.IsVisible = true;
        Next.Text = "Find changes";
        Back.Text = "Cancel";
        Next.IsEnabled = true;
        Message(null);
        _ = Scroll.ScrollToAsync(0, 0, false);
    }

    private async Task FindAsync()
    {
        var locked = slots.SelectMany(slot => slot.Foods.Where(f => slot.Keep || f.Keep)).Select(f => f.Id).ToHashSet();
        var review = source! with { Focus = (WeekFocus)FocusChoice.SelectedIndex, Method = (WeekMethod)Method.SelectedIndex };
        var request = new DailyBalance(review, day, locked);
        Message("Checking your remaining meals…");
        var token = lifetime.Token;
        var picks = await Task.Run(() => request.Suggest(token));
        if (token.IsCancellationRequested) return;
        if (picks.Length == 0)
        {
            Message(slots.All(s => s.Keep || s.Foods.All(f => f.Keep)) ? "Leave at least one food unlocked."
                : review.Focus == WeekFocus.Calories && request.Plan.Targets.Calories == null
                ? "Set a calorie target or choose a different focus."
                : "No suitable changes found. Try another focus or unlock a food.");
            return;
        }
        options = picks.Select(p => new BalanceOption(p)).ToArray();
        BindableLayout.SetItemsSource(Choices, options);
        balance = request;
        Setup.IsVisible = false;
        Review.IsVisible = true;
        Back.Text = "Edit choices";
        Next.Text = "Apply changes";
        UpdateList.IsChecked = false;
        await RefreshAsync();
        await Scroll.ScrollToAsync(0, 0, false);
    }

    private async void ChoiceChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (busy || balance == null || sender is not CheckBox { BindingContext: BalanceOption item } ||
            item.Include == e.Value) return;
        item.Include = e.Value;
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        int id = ++revision;
        var request = balance!;
        var selected = options.Where(o => o.Include).Select(o => o.Pick).ToArray();
        preview = null;
        Next.IsEnabled = false;
        var current = await Task.Run(() => request.Preview(selected));
        if (id != revision || lifetime.IsCancellationRequested) return;
        preview = current;
        var calories = current.Metrics.Single(m => m.Field == SwapGoal.Calories);
        Energy.Text = $"{calories.Before} → {calories.After} kcal";
        Context.Text = $"{selected.Length} of {options.Length} selected · {FocusChoice.SelectedItem}";
        if (calories.Target is double target) Context.Text += $" · Target {Nutrition.FormatCalories(target)}";
        Totals.Show(current.Metrics);
        Checks.Text = current.Checks.Report.Length > 0 ? current.Checks.Report :
            "No messages for these changes. Review your enabled checks in Health.";
        Groceries.Text = current.Week.ShoppingChanges(request.Source.Menu.Recipes);
        var needs = current.Week.Supplies;
        Stock.Text = needs.Length > 0 ? $"Pantry · {needs.Count(c => c.Ready)} of {needs.Length} ingredients on hand" : "";
        Message(current.Block);
        Next.IsEnabled = current.Block == null;
    }

    private async void NextClicked(object? sender, EventArgs e)
    {
        if (source == null || busy) return;
        busy = true;
        Scroll.IsEnabled = false;
        Next.IsEnabled = false;
        try
        {
            if (balance == null) { await FindAsync(); return; }
            if (preview is not { Block: null } change) return;
            bool list = UpdateList.IsChecked;
            string summary = string.Join("\n\n", change.Selected.Select(s => s.Summary)) +
                (list ? "\n\nUpdate this week’s shopping list." : "\n\nKeep your current shopping list.");
            if (!await DisplayAlertAsync("Update this day?", summary, "Apply", "Cancel") || lifetime.IsCancellationRequested) return;
            var today = DailyNavigation.Today;
            bool applied = await Task.Run(() => diary.TryBalanceDay(change, today, list));
            if (!applied) await DisplayAlertAsync("Plan changed", "Nothing was applied. Reopen the day to review the latest plan.", "OK");
            if (!lifetime.IsCancellationRequested) await Navigation.PopAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            Message("Couldn’t complete the review. Reopen the plan to try again.");
        }
        finally
        {
            busy = false;
            Scroll.IsEnabled = true;
            Next.IsEnabled = balance == null || preview is { Block: null };
        }
    }

    private void Message(string? text)
    {
        Status.Text = text;
        Status.IsVisible = text != null;
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        if (balance == null) await Navigation.PopAsync();
        else Configure();
    }

    protected override bool OnBackButtonPressed()
    {
        if (busy) return true;
        if (balance == null) return base.OnBackButtonPressed();
        Configure();
        return true;
    }
}
