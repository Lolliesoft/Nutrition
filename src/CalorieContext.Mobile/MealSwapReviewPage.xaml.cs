using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class MealSwapReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly MealAlternativesPage options;
    private readonly MealSwapMenu menu;
    private readonly MealAlternative choice;
    private readonly SwapGoal goal;
    private readonly double servings;
    private readonly HashSet<DateOnly> additional = [];
    private MealSwapScope scope;
    private MealSwapPreview? preview;
    private DateOnly[] dates = [];
    private int version;
    private bool saving;

    internal MealSwapReviewPage(DiaryStore diary, MealAlternativesPage options, MealSwapMenu menu,
        MealAlternative choice, SwapGoal goal, double servings)
    {
        this.diary = diary;
        this.options = options;
        this.menu = menu;
        this.choice = choice;
        this.goal = goal;
        this.servings = servings;
        InitializeComponent();
        Original.Text = $"{menu.Original.Heading}\nReplacing {menu.Original.Summary}";
        Replacement.Text = choice.Name;
        Portion.Text = choice.Portion;
        Impact.Text = choice.Difference + " per meal";
        MoreDates.IsVisible = menu.Repeats.Length > 0;
        Contents.Text = $"Before\n{Describe(menu.Original.Foods)}\n\nAfter\n{Describe(choice.Foods)}";
        if (choice.Foods.Any(f => f.HasRecipe))
            Contents.Text += $"\n\nFoods and recipe ingredients\n{Describe(choice.Ingredients)}";

        static string Describe(IEnumerable<DiaryEntry> entries) => string.Join("\n", entries.Select(f =>
            $"{f.Name} · {(f.PortionDescription is string portion ? portion + " · " : "")}{f.Energy}"));
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (preview == null && !saving) await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    private void DatesClicked(object? sender, EventArgs e)
    {
        if (RepeatDates.Children.Count == 1)
        {
            foreach (var repeat in menu.Repeats)
            {
                var box = new CheckBox { AutomationId = $"SwapAlso{repeat.Day:yyyyMMdd}" };
                box.SetDynamicResource(CheckBox.ColorProperty, "Accent");
                SemanticProperties.SetDescription(box, $"Also swap {repeat.Meal} on {repeat.Day:D}");
                box.CheckedChanged += async (_, args) =>
                {
                    if (args.Value) additional.Add(repeat.Day);
                    else additional.Remove(repeat.Day);
                    await LoadAsync();
                };
                var label = new Label { Text = repeat.Day.ToString("dddd, MMM d, yyyy"), VerticalOptions = LayoutOptions.Center };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => box.IsChecked = !box.IsChecked;
                label.GestureRecognizers.Add(tap);
                var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 6 };
                row.Add(box);
                row.Add(label, 1);
                RepeatDates.Children.Add(row);
            }
        }
        RepeatDates.IsVisible = !RepeatDates.IsVisible;
        SetDateTitle();
    }

    private void SetDateTitle()
    {
        string count = additional.Count > 0 ? $"{additional.Count} more selected" :
            $"{menu.Repeats.Length} later {(menu.Repeats.Length == 1 ? "match" : "matches")}";
        MoreDates.Text = $"Also swap · {count}  {(RepeatDates.IsVisible ? "▴" : "▾")}";
    }

    private async Task LoadAsync()
    {
        int request = ++version;
        SetDateTitle();
        preview = null;
        Apply.IsEnabled = false;
        var selected = additional.ToArray();
        Status.Text = "Checking projections and stock…";
        Status.IsVisible = true;
        Projection.IsVisible = false;
        try
        {
            var result = await Task.Run(() => diary.PreviewMealSwap(menu, choice, goal, servings, selected));
            if (request != version) return;
            if (result == null)
            {
                Status.Text = "A meal changed. Reopen the planner for a fresh comparison.";
                return;
            }
            var changes = result.Changes;
            dates = changes.Select(change => change.Before.Day).ToArray();
            DateScope.ItemsSource = dates.Select(date => date.ToString("ddd, MMM d, yyyy")).ToArray();
            DateScope.SelectedIndex = 0;
            DateScope.IsVisible = dates.Length > 1;
            preview = result;
            ShowComparison();

            var alerts = changes.SelectMany(c => c.Advisor.Alerts.Select(a => $"{c.Before.Day:MMM d} · {a}")).ToArray();
            Advisor.Text = alerts.Length == 0 ? "Health Advisor" : $"Health Advisor · {alerts.Length} to review";
            Alerts.IsVisible = alerts.Length > 0;
            Alerts.Text = string.Join("\n\n", alerts);
            CheckDetails.IsVisible = changes.Any(c => c.Advisor.Details.Count > 0);
            Notes.Text = menu.MissingLabels(choice.Ingredients)
                ? "Some ingredient lists are unavailable. Check the current package."
                : CheckDetails.IsVisible || Alerts.IsVisible ? "Checks use each projected day. Check packages for missing information."
                : "No active checks to show. Check the current package labels.";
            Shopping.Text = string.Join("\n\n", result.Weeks.Select(w =>
                $"{w.Week.DateRange}\n{w.ShoppingChanges(menu.Recipes)}"));
            RefreshText.Text = result.Weeks.Length > 1 ? $"Update {result.Weeks.Length} shopping lists" : "Update shopping list";
            Stock.Text = string.Join("\n\n", result.Weeks.Select(w => $"{w.Week.DateRange}\n" +
                string.Join("\n", w.Supplies.Select(item => $"{item.Name} · {item.Amounts} · {item.Detail}"))));
            Apply.Text = dates.Length == 1 ? "Swap meal" : $"Swap {dates.Length} meals";
            Projection.IsVisible = Apply.IsEnabled = true;
            Status.IsVisible = false;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (request == version) Status.Text = "Couldn’t preview the plan. Go back and try again.";
        }
    }

    private void DateChanged(object? sender, EventArgs e) => ShowComparison();
    private void ScopeClicked(object? sender, EventArgs e)
    {
        scope = sender == Week ? MealSwapScope.Week : sender == Day ? MealSwapScope.Day : MealSwapScope.Meal;
        ShowComparison();
    }

    private void ShowComparison()
    {
        if (preview == null || DateScope.SelectedIndex < 0 || DateScope.SelectedIndex >= dates.Length) return;
        var date = dates[DateScope.SelectedIndex];
        var week = preview.Weeks.Single(w => date >= w.Week.First && date <= w.Week.Last);
        foreach (var button in new[] { Meal, Day, Week })
        {
            bool selected = button == (scope == MealSwapScope.Meal ? Meal : scope == MealSwapScope.Day ? Day : Week);
            button.SetDynamicResource(Button.BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
        }
        Basis.Text = scope switch
        {
            MealSwapScope.Meal => $"{menu.Original.Meal} · Planned portions only",
            MealSwapScope.Day => $"{date:ddd, MMM d} · Logged + planned",
            _ => $"{week.Week.DateRange} · Logged + planned · {week.Changes.Length} swapped"
        };
        var rows = preview.Compare(scope, date);
        BindableLayout.SetItemsSource(Comparison, rows);
        Gaps.IsVisible = rows.Any(r => r.Incomplete);
    }

    private void ToggleRefresh(object? sender, TappedEventArgs e) => RefreshLists.IsChecked = !RefreshLists.IsChecked;

    private void DetailsClicked(object? sender, EventArgs e)
    {
        Contents.IsVisible = !Contents.IsVisible;
        Details.Text = Contents.IsVisible ? "Meal portions  ▴" : "Meal portions  ▾";
    }

    private async void ChecksClicked(object? sender, EventArgs e)
    {
        if (preview != null)
            await DisplayAlertAsync("Health Advisor", string.Join("\n\n", preview.Changes.Select(c =>
                $"{c.Before.Day:D}\n{c.Advisor.Report}")), "Close");
    }

    private async void BackClicked(object? sender, EventArgs e)
    {
        if (!saving) await Navigation.PopAsync();
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void ApplyClicked(object? sender, EventArgs e)
    {
        if (saving || preview is not { } reviewed) return;
        saving = true;
        Scroll.IsEnabled = Back.IsEnabled = Apply.IsEnabled = false;
        try
        {
            bool refresh = RefreshLists.IsChecked;
            var changes = reviewed.Changes;
            var summary = $"{choice.Name} · {choice.Portion}\n" +
                string.Join("\n", changes.Select(c => $"{c.Before.Day:ddd, MMM d, yyyy} · {c.Before.Meal}")) +
                (refresh ? "\n\nRefresh the shopping list for each selected week."
                    : "\n\nKeep saved shopping lists as they are. You can refresh them later.") +
                "\nLogged meals and pantry stock stay unchanged.";
            if (menu.MissingLabels(choice.Ingredients)) summary += "\n\nIngredients are incomplete. Check the packages.";
            foreach (var change in changes.Where(c => c.Advisor.Alerts.Count > 0))
                summary += $"\n\n{change.Before.Day:MMM d} · Health Advisor\n" + string.Join("\n", change.Advisor.Alerts);
            if (!await DisplayAlertAsync("Replace planned meals?", summary, Apply.Text, "Cancel") ||
                Navigation.NavigationStack.LastOrDefault() != this) return;
            var today = DailyNavigation.Today;
            if (!await Task.Run(() => diary.TrySwapMeal(reviewed, today, refresh)))
            {
                preview = null;
                Status.Text = "The plan, meals, checks or stock changed. Reopen the planner to review again.";
                Status.IsVisible = true;
                return;
            }
            if (Navigation.NavigationStack.LastOrDefault() != this) return;
            Navigation.RemovePage(options);
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "Couldn’t swap these meals. Reopen the planner and try again.";
            Status.IsVisible = true;
        }
        finally
        {
            saving = false;
            Scroll.IsEnabled = Back.IsEnabled = true;
            Apply.IsEnabled = preview != null;
        }
    }
}
