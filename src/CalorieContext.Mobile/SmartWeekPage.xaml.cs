using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

public partial class SmartWeekPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private readonly MealPlanWeek week;
    private SmartWeek? source;
    private WeekSlot[] slots = [];
    private WeekMenu? menu;
    private int selected, generation;
    private bool busy, reload;

    internal SmartWeekPage(DiaryStore diary, FoodCatalog catalog, MealPlanWeek week, DateOnly date)
    {
        this.diary = diary;
        this.catalog = catalog;
        this.week = week;
        selected = Math.Clamp(date.DayNumber - week.First.DayNumber, 0, week.Last.DayNumber - week.First.DayNumber);
        InitializeComponent();
        Dates.Text = week.DateRange;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!busy && (source == null || reload)) await GenerateAsync(source != null);
    }

    protected override void OnDisappearing()
    {
        generation++;
        base.OnDisappearing();
    }

    private async Task GenerateAsync(bool keepLocks)
    {
        if (busy) return;
        int version = ++generation;
        busy = true;
        Plan.IsEnabled = Save.IsEnabled = Library.IsVisible = false;
        Status.Text = "Matching meals to your targets and pantry…";
        try
        {
            var today = DailyNavigation.Today;
            var result = await Task.Run(() =>
            {
                var data = keepLocks && !reload ? source! : diary.ReadSmartWeek(week, today);
                if (keepLocks && reload)
                    data = source! with { Days = source!.Days.Zip(data.Days, (original, updated) =>
                        original with { Hints = updated.Hints }).ToArray() };
                return (data, picks: data.Suggest(keepLocks ? slots : null, includePast: week.Last < today));
            });
            if (version != generation) return;
            reload = false;
            menu = null;
            source = result.data;
            slots = result.picks;
            if (source.Days[0].Recipes.Count == 0 && !slots.Any(s => s.Leftover != null) || slots.Length == 0)
            {
                Plan.IsVisible = Save.IsVisible = false;
                Library.IsVisible = source.Days[0].Recipes.Count == 0;
                Status.Text = Library.IsVisible ? "Save a recipe to start planning." : "Every meal already has food logged or planned.";
                return;
            }
            Plan.IsVisible = Save.IsVisible = true;
            Status.Text = "Logged and planned meals stay in place." +
                (week.First < today && week.Last >= today ? " Automatic picks start today." : "") +
                " Averages use days with complete values.";
            ShowDay();
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException)
        {
            Status.Text = "Couldn’t build this week. Reopen the planner to try again.";
            Plan.IsVisible = Save.IsVisible = false;
        }
        finally { busy = false; Plan.IsEnabled = true; Save.IsEnabled = menu?.Additions.Length > 0; }
    }

    private void ShowDay()
    {
        var data = source!;
        Strip.Clear();
        Strip.ColumnDefinitions.Clear();
        for (int i = 0; i < data.Days.Length; i++)
        {
            int index = i;
            var day = data.Days[i].Day;
            var button = new Button { Text = day.ToString("ddd\nd"), Padding = 0, FontSize = 12,
                LineBreakMode = LineBreakMode.WordWrap, MinimumWidthRequest = 0, HeightRequest = 54, CornerRadius = 11 };
            button.SetDynamicResource(BackgroundColorProperty, i == selected ? "Accent" : "CardSurface");
            button.SetDynamicResource(Button.TextColorProperty, i == selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, day.ToString("D") + (i == selected ? ", selected" : ""));
            button.Clicked += (_, _) => { selected = index; ShowDay(); };
            Strip.ColumnDefinitions.Add(new(GridLength.Star));
            Strip.Add(button, i);
        }
        var current = data.Days[selected];
        DayTitle.Text = $"{current.Day:ddd, MMM d} · {current.Hints!.Preference.Label}";
        Rows.Clear();
        if (current.OpenMeals.Length == 0) Rows.Add(new Label { Text = "All meals already have entries." });
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Day == current.Day) Rows.Add(BuildRow(i, current));
        ShowPreview();
    }

    private Border BuildRow(int index, SmartMealPlan day)
    {
        var slot = slots[index];
        var recipes = day.Recipes;
        var title = new Label { Text = slot.Meal, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        var keep = new CheckBox { IsChecked = slot.Locked };
        SemanticProperties.SetDescription(keep, $"Keep {slot.Meal} when regenerating");
        var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(44)] };
        head.Add(title);
        head.Add(new Label { Text = "Lock", FontSize = 14, VerticalOptions = LayoutOptions.Center }, 1);
        head.Add(keep, 2);
        keep.CheckedChanged += (_, e) => slots[index] = slots[index] with { Locked = e.Value };
        if (slot.Leftover is { } portion)
        {
            var batch = source!.Leftovers.Single(b => b.Id == portion.LeftoverId);
            return PlannerSheet.Panel(head, PlannerSheet.Heading(batch.Name),
                PlannerSheet.Note($"Leftovers · {portion.PortionDescription} · {portion.Energy} · Cooked {batch.Cooked:MMM d}"),
                PlannerSheet.Tap("Choose a recipe or leave open", () =>
                {
                    slots[index] = new(slot.Day, slot.Meal, null, true);
                    ShowDay();
                    return Task.CompletedTask;
                }));
        }
        var picker = new Picker { Title = slot.Meal, FontSize = 16 };
        picker.Items.Add("Leave open");
        foreach (var recipe in recipes) picker.Items.Add((recipe.Info.Favorite ? "★ " : "") + recipe.Name);
        picker.SelectedIndex = slot.Pick == null ? 0 : recipes.ToList().IndexOf(slot.Pick.Recipe) + 1;
        SemanticProperties.SetDescription(picker, slot.Meal + " recipe");
        var minus = Step("−", "Decrease");
        var plus = Step("+", "Increase");
        var label = new Label { HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, FontSize = 14 };
        var stepper = new Grid { ColumnDefinitions = [new(48), new(GridLength.Star), new(48)] };
        stepper.Add(minus);
        stepper.Add(label, 1);
        stepper.Add(plus, 2);
        var reasons = PlannerSheet.Note("");
        var ingredients = PlannerSheet.Tap("Review ingredients", () => ReviewIngredientsAsync(index));
        var card = new Border { Padding = new Thickness(12, 4, 12, 10), StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = new VerticalStackLayout { Children = { head, picker, stepper, reasons, ingredients } } };
        card.SetDynamicResource(BackgroundColorProperty, "CardSurface");
        card.SetDynamicResource(Border.StrokeProperty, "CardStroke");
        picker.SelectedIndexChanged += (_, _) => Set(picker.SelectedIndex <= 0 ? null :
            new(slot.Meal, recipes[picker.SelectedIndex - 1], 1));
        minus.Clicked += (_, _) => Adjust(-0.25);
        plus.Clicked += (_, _) => Adjust(0.25);
        Describe(slot.Pick);
        return card;

        Button Step(string text, string action)
        {
            var button = new Button { Text = text };
            button.SetDynamicResource(StyleProperty, "DateStep");
            SemanticProperties.SetDescription(button, $"{action} {slot.Meal} servings");
            return button;
        }
        void Describe(MealChoice? pick)
        {
            reasons.IsVisible = false;
            stepper.IsVisible = ingredients.IsVisible = pick != null;
            if (pick == null) return;
            int times = day.Hints!.Frequency(pick.Recipe, slot.Meal);
            reasons.Text = pick.Changes != null ? "Modified · saves as individual ingredients for this meal only." :
                times > 0 ? $"Logged at {slot.Meal.ToLowerInvariant()} on {times} of the past 28 days." : "";
            reasons.IsVisible = reasons.Text.Length > 0;
            label.Text = Recipe.DescribeServings(pick.Servings) + " · " + pick.Entry(day.Day).Energy;
            minus.IsEnabled = pick.Servings > 0.25;
            plus.IsEnabled = pick.Servings < 10;
        }
        void Adjust(double change)
        {
            if (slots[index].Pick is { } pick) Set(pick with { Servings = Math.Clamp(pick.Servings + change, 0.25, 10) });
        }
        void Set(MealChoice? pick)
        {
            slots[index] = slot with { Pick = pick, Locked = true };
            keep.IsChecked = true;
            Describe(pick);
            ShowPreview();
        }
    }

    private async void PreferencesClicked(object? sender, EventArgs e)
    {
        if (busy || source == null) return;
        await Navigation.PushAsync(new WeekPreferencesPage(diary, source, selected, () => reload = true));
    }

    private async Task ReviewIngredientsAsync(int index)
    {
        var slot = slots[index];
        if (slot.Pick is not { } pick) return;
        var batch = pick.Effective.Ingredients.ToArray();
        var choices = batch.Select((i, n) => $"{n + 1}. {i.Name}").ToList();
        if (pick.Changes != null) choices.Add("Restore original recipe");
        var selectedItem = await DisplayActionSheetAsync("Choose an ingredient to swap", "Cancel", null, choices.ToArray());
        int item = choices.IndexOf(selectedItem ?? "");
        if (item < 0) return;
        if (item == batch.Length)
        {
            slots[index] = slot with { Pick = pick with { Changes = null }, Locked = true };
            ShowDay();
            return;
        }
        var swap = new RecipeSwapBatch(batch, item, pick.Recipe.Servings, pick.Recipe.Id) { IsWeekPreview = true };
        await Navigation.PushAsync(new FoodSwapPage(diary, catalog, swap.Target(slot.Day), replaceIngredient: replacement =>
        {
            if (slots[index] != slot) return false;
            var changed = batch.ToArray();
            changed[item] = replacement;
            slots[index] = slot with { Pick = pick with { Changes = changed }, Locked = true };
            ShowDay();
            return true;
        }));
    }

    private void ShowPreview()
    {
        try
        {
            menu = source!.Preview(slots);
            string Average(PlanMetric metric)
            {
                var avg = TrendAverage.FromCompleteDays(menu.Days.Select(d => metric.Read(d.Preview.Totals).Logged));
                return avg.Amount is double n ? $"{metric.Format(Math.Round(n, 1))} ({avg.Days}d)" : "—";
            }
            Energy.Text = Average(PlanMetric.Calories);
            Macros.Text = string.Join("  ·  ", PlanMetric.All.Skip(1).Select(m => $"{m.Name} {Average(m)}"));
            var totals = menu.Days[selected].Preview.Totals;
            Detail.Text = string.Join("\n", PlanMetric.All.Select(m =>
                $"{m.Name}  {m.ProjectedAmount(m.Read(totals).Logged)}  ·  {m.Impact(m.Read(totals)).Balance}"));
            var day = source.Days[selected];
            var goals = day.Hints!.Baselines(day.Existing.ProjectedEntries().Concat(menu.Days[selected].Preview.Additions));
            foreach (var goal in goals) Detail.Text += $"\n{goal.Nutrient.Name} · {goal.Balance.ProgressText}";
            var gaps = menu.Supplies.Where(i => !i.Ready).Select(i => $"{i.Name} · {i.Detail}").ToArray();
            Shortages.Text = gaps.Length > 0 ? string.Join("\n", gaps) :
                menu.Supplies.Length == 0 ? "No ingredients planned" : "All ingredients on hand";
            Advisor.Text = menu.Alerts.Length > 0 ? $"Health Advisor · {menu.Alerts.Length} to review" : "Health Advisor · Review checks";
            Advisor.SetDynamicResource(Button.TextColorProperty, menu.Alerts.Length > 0 ? "HealthAlert" : "HealthInfo");
            int count = slots.Count(s => s.Pick != null || s.Leftover != null);
            Save.Text = count == 0 ? "No new meals selected" : count == 1 ? "Save 1 meal to draft" : $"Save {count} meals to draft";
            Save.IsEnabled = count > 0;
        }
        catch (InvalidDataException)
        {
            menu = null;
            Save.IsEnabled = false;
            Status.Text = "Check the selected recipes and portions.";
        }
    }

    private string Overview() => string.Join("\n\n", menu!.Days.Select(day =>
        $"{day.Date:ddd, MMM d} · {PlanMetric.Calories.ProjectedAmount(day.Preview.Totals.Calories.Logged)} projected\n" +
        (day.Preview.Additions.Length == 0 ? "No new meals" : string.Join("\n", day.Preview.Additions.Select(e =>
            $"{e.Meal} · {e.Name} · {e.PortionDescription}")))));

    private async void PreviewClicked(object? sender, EventArgs e)
    {
        if (menu != null) await DisplayAlertAsync("Meals to add", Overview(), "Close");
    }

    private async void AdvisorClicked(object? sender, EventArgs e)
    {
        if (menu == null) return;
        var reports = menu.Days.Where(d => d.Preview.Advisor.Report.Length > 0)
            .Select(d => $"{d.Date:ddd, MMM d}\n{d.Preview.Advisor.Report}");
        await DisplayAlertAsync("Health Advisor", "Check original labels. Missing data limits these checks.\n\n" +
            string.Join("\n\n", reports), "Close");
    }

    private async void RegenerateClicked(object? sender, EventArgs e) => await GenerateAsync(true);

    private async void LibraryClicked(object? sender, EventArgs e)
    {
        source = null;
        await Navigation.PushAsync(new RecipeLibraryPage(diary, catalog, week.First.AddDays(selected), null, EntryDestination.Draft));
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || menu == null || source == null || menu.Additions.Length == 0) return;
        busy = true;
        Plan.IsEnabled = Save.IsEnabled = false;
        try
        {
            string alerts = menu.Alerts.Length == 0 ? "" : "Review these checks\n" + string.Join("\n", menu.Alerts) + "\n\n";
            if (!await DisplayAlertAsync("Save week to draft?", alerts + Overview(), "Save to draft", "Go back")) return;
            bool saved = await Task.Run(() => diary.TrySaveSmartWeek(source, slots, DailyNavigation.Today));
            if (!ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            if (saved) await Navigation.PopAsync();
            else
            {
                await DisplayAlertAsync("Week changed", "Nothing was saved. Review the refreshed plan.", "Reload");
                busy = false;
                await GenerateAsync(false);
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t save", "Check your week and try again.", "Close");
        }
        finally { busy = false; Plan.IsEnabled = true; Save.IsEnabled = menu?.Additions.Length > 0; }
    }
}
