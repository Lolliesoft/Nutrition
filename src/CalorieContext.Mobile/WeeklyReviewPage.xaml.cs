using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WeeklyReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly MealPlanWeek week;
    private readonly HashSet<DateOnly> selected = [];
    private WeeklyImprovements? source;
    private WeekSuggestion[] suggestions = [];
    private WeekPreview? preview;
    private CancellationTokenSource? loading;
    private bool busy;
    private bool stale;

    internal WeeklyReviewPage(DiaryStore diary, MealPlanWeek week)
    {
        this.diary = diary;
        this.week = week;
        InitializeComponent();
        Range.Text = week.DateRange;
        Goal.ItemsSource = new[] { "Balanced", "Closer to calorie target", "Higher protein", "Higher fibre",
            "Lower sodium", "Lower saturated fat" };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Goal.SelectedIndex < 0) Goal.SelectedIndex = 0;
        else if (source == null && !busy) _ = LoadAsync();
    }

    protected override void OnDisappearing()
    {
        loading?.Cancel();
        base.OnDisappearing();
    }

    private async void GoalChanged(object? sender, EventArgs e)
    {
        if (Goal.SelectedIndex >= 0) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        var focus = (WeekFocus)Goal.SelectedIndex;
        var today = DailyNavigation.Today;
        selected.Clear();
        suggestions = [];
        source = null;
        stale = false;
        BindableLayout.SetItemsSource(Cards, null);
        Next.IsEnabled = false;
        Next.Text = "Preview changes";
        Summary.Text = "Checking planned meals…";
        ShowStatus(null);
        Help.Text = focus switch
        {
            WeekFocus.Balanced => "Weighs your targets, protein, fibre, sodium and saturated fat.",
            WeekFocus.Calories => "Uses your calorie target for each day, including food already logged.",
            WeekFocus.Protein => "Looks for more protein, closer to your target if you set one.",
            _ => "Compares planned portions only when both meals report this nutrient."
        };
        Note.Text = "";
        try
        {
            var result = await Task.Run(() =>
            {
                var review = diary.ReadWeeklyImprovements(week, today, focus);
                return (Source: review, Picks: review?.Suggest(request.Token) ?? []);
            }, request.Token);
            if (request.IsCancellationRequested) return;
            source = result.Source;
            suggestions = result.Picks;
            if (source == null || suggestions.Length == 0)
            {
                Summary.Text = "No suggestions this time";
                Note.Text = source == null ? "Plan a meal for today or later. Meals with reserved leftovers stay as planned."
                    : source.Menu.Recipes.Count == 0 && source.Menu.Saved.Length == 0
                    ? "Save a recipe or meal first, then return here to compare it with your plan."
                    : focus == WeekFocus.Calories && !source.Days.Any(d => d.Day >= today && d.Plan.Targets.Calories != null)
                    ? "Set a calorie target for this week or choose another focus."
                    : "Try a different focus or add recipes with more complete nutrition. Suggestions skip Health Advisor alerts, Problem Foods and reserved leftovers.";
                return;
            }
            Summary.Text = suggestions.Length == 1 ? "1 suggested swap" : $"{suggestions.Length} suggested swaps";
            Note.Text = "One suggestion per day from your recipes and saved meals. Logged foods, past dates and meals with reserved leftovers stay unchanged. Check package labels for missing details.";
            BindableLayout.SetItemsSource(Cards, suggestions);
            ShowStatus("Select the meals you want to change.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            if (!request.IsCancellationRequested)
                Summary.Text = "Couldn’t load this week. Reopen the review to try again.";
        }
        finally
        {
            if (loading == request) loading = null;
        }
    }

    private void PickChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (sender is not CheckBox { BindingContext: WeekSuggestion pick } || busy || preview != null) return;
        if (e.Value) selected.Add(pick.Meal.Day);
        else selected.Remove(pick.Meal.Day);
        UpdateButton();
    }

    private void UpdateButton()
    {
        Next.IsEnabled = !stale && selected.Count > 0;
        Next.Text = preview == null ? "Preview changes" : selected.Count == 1 ? "Apply 1 swap" : $"Apply {selected.Count} swaps";
        ShowStatus(stale ? "The plan, choices or checks changed. Reopen the review to start again."
            : preview != null ? null : selected.Count == 0 ? "Select the meals you want to change."
            : $"{selected.Count} of {suggestions.Length} selected");
    }

    private void ShowStatus(string? message)
    {
        Status.Text = message;
        Status.IsVisible = message != null;
    }

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (source != null && sender is Button { BindingContext: WeekSuggestion pick })
            await DisplayAlertAsync(pick.Heading, source.Describe(pick), "Close");
    }

    private async Task ShowPreviewAsync(WeeklyImprovements review)
    {
        var choices = suggestions.Where(s => selected.Contains(s.Meal.Day)).ToArray();
        if (choices.Length == 0) return;
        var result = await Task.Run(() => review.Preview(choices));
        if (Navigation.NavigationStack.LastOrDefault() != this) return;
        preview = result;
        int days = review.Days.Count(d => d.Draft.Count > 0 || d.Plan.Logged.Count > 0);
        var averages = result.Averages();
        Basis.Text = $"Logged + planned · {days} {(days == 1 ? "day" : "days")} with food. Each row uses the same complete days before and after."
            + (averages.Any(row => row.Count < days) ? " Missing values are excluded." : "");
        BindableLayout.SetItemsSource(Comparison, averages);
        Changes.Text = string.Join("\n", choices.Select(s => $"{s.Heading} → {s.To}"));
        Warnings.IsVisible = choices.Any(s => s.HasWarning);
        Warnings.Text = "Some nutrients or ingredients are missing. Check the packages before using these swaps.";
        Shopping.Text = result.Week.ShoppingChanges(review.Menu.Recipes);
        Supplies.Text = string.Join("\n\n", result.Week.Supplies.Select(c => $"{c.Name} · {c.Detail}\n{c.Amounts}"));
        RefreshList.IsChecked = false;
        Options.IsVisible = false;
        Preview.IsVisible = true;
        Back.Text = "Edit choices";
        await Scroll.ScrollToAsync(0, 0, false);
    }

    private async Task ApplyAsync(WeekPreview reviewed)
    {
        bool refresh = RefreshList.IsChecked;
        string summary = Changes.Text + (refresh ? "\n\nUpdate this week’s shopping list." : "\n\nKeep the current shopping list.")
            + (Warnings.IsVisible ? "\n\n" + Warnings.Text : "");
        if (!await DisplayAlertAsync("Replace planned meals?", summary, "Apply", "Cancel") ||
            Navigation.NavigationStack.LastOrDefault() != this) return;
        var today = DailyNavigation.Today;
        if (!await Task.Run(() => diary.TryImproveWeek(reviewed, today, refresh)))
        {
            stale = true;
            return;
        }
        if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
    }

    private async void NextClicked(object? sender, EventArgs e)
    {
        if (busy || stale || source == null || selected.Count == 0) return;
        busy = true;
        Next.IsEnabled = Back.IsEnabled = Scroll.IsEnabled = false;
        string? error = null;
        try
        {
            if (preview == null) await ShowPreviewAsync(source);
            else await ApplyAsync(preview);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            error = "Couldn’t update this week. Reopen the review and try again.";
        }
        finally
        {
            busy = false;
            Back.IsEnabled = Scroll.IsEnabled = true;
            UpdateButton();
            if (error != null) ShowStatus(error);
        }
    }

    private void ToggleRefresh(object? sender, TappedEventArgs e) => RefreshList.IsChecked = !RefreshList.IsChecked;

    private void Edit()
    {
        preview = null;
        Preview.IsVisible = false;
        Options.IsVisible = true;
        Back.Text = "Cancel";
        UpdateButton();
        _ = Scroll.ScrollToAsync(0, 0, false);
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        if (preview != null && !stale) Edit();
        else await Navigation.PopAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (busy) return true;
        if (preview == null || stale) return base.OnBackButtonPressed();
        Edit();
        return true;
    }
}
