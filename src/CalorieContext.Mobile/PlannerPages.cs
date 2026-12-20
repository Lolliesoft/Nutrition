using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal abstract class PlannerSheet : ContentPage
{
    protected readonly VerticalStackLayout Body = new() { Spacing = 11, Padding = new Thickness(16, 10, 16, 24) };

    protected PlannerSheet(string title)
    {
        Title = title;
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.All, Children = { new ScrollView { Content = Body } } };
    }

    internal static Label Heading(string title) => new() { Text = title, FontAttributes = FontAttributes.Bold,
        FontSize = 18, VerticalOptions = LayoutOptions.Center };

    internal static Label Note(string text)
    {
        var note = new Label { Text = text };
        note.SetDynamicResource(StyleProperty, "Caption");
        return note;
    }

    internal static Border Panel(params View[] views)
    {
        var stack = new VerticalStackLayout { Spacing = 8 };
        foreach (var view in views) stack.Add(view);
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        return card;
    }

    internal static Grid Pair(View a, View b, bool auto = false)
    {
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = [new(GridLength.Star), new(auto ? GridLength.Auto : GridLength.Star)] };
        row.Add(a);
        row.Add(b, 1);
        return row;
    }

    internal static Button Tap(string text, Func<Task> action, bool primary = false)
    {
        var button = new Button { Text = text, LineBreakMode = LineBreakMode.WordWrap, Padding = new Thickness(8, 6) };
        button.SetDynamicResource(StyleProperty, primary ? "ActionButton" : "SecondaryButton");
        button.Clicked += async (_, _) =>
        {
            if (!button.IsEnabled) return;
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
            {
                if (button.Window?.Page is not { } page) return;
                await page.DisplayAlertAsync("Please review", ex is InvalidDataException ? ex.Message :
                    "Unable to finish. Reopen this page and try again.", "Close");
            }
            finally { button.IsEnabled = true; }
        };
        return button;
    }
}

internal sealed class WeekPreferencesPage : PlannerSheet
{
    internal WeekPreferencesPage(DiaryStore diary, SmartWeek data, int selected, Action applied) : base("Planning preferences")
    {
        var original = data.Settings;
        var dates = original.Dates.ToArray();
        var options = original.Options;
        int current = selected;
        var date = new Picker { Title = "Day", ItemsSource = data.Days.Select(d => d.Day.ToString("dddd, MMM d")).ToList(),
            SelectedIndex = selected };
        var activity = new Picker { Title = "Day type", ItemsSource = new[] { "Standard", "Workout", "Rest" } };
        var priority = new Picker { Title = "Meal focus", ItemsSource = new[] { "Balanced", "Protein", "Carbs" } };
        var workout = new Entry { Placeholder = "Workout name (optional)", MaxLength = 80 };
        var history = Tap("", () =>
        {
            activity.SelectedIndex = (int)PlanActivity.Workout;
            workout.Text = data.Days[current].Hints!.Pattern!.Name;
            return Task.CompletedTask;
        });
        activity.SelectedIndexChanged += (_, _) => workout.IsVisible = activity.SelectedIndex == (int)PlanActivity.Workout;
        void LoadDay()
        {
            var choice = dates[current];
            activity.SelectedIndex = (int)choice.Activity;
            priority.SelectedIndex = (int)choice.Priority;
            workout.Text = choice.Workout;
            if (data.Days[current].Hints!.Pattern is { } pattern)
            {
                history.Text = $"Use {pattern.Name} · {pattern.Dates} of last 4 {data.Days[current].Day:dddd}s";
                history.IsVisible = true;
            }
            else history.IsVisible = false;
        }
        void Capture()
        {
            var type = (PlanActivity)activity.SelectedIndex;
            dates[current] = new(type, (MealPriority)priority.SelectedIndex,
                type == PlanActivity.Workout && !string.IsNullOrWhiteSpace(workout.Text) ? workout.Text.Trim() : null);
        }
        date.SelectedIndexChanged += (_, _) =>
        {
            if (date.SelectedIndex < 0) return;
            Capture();
            current = date.SelectedIndex;
            LoadDay();
        };
        LoadDay();
        var familiar = new Switch { IsToggled = options.Familiar };
        var nutrients = new Switch { IsToggled = options.Nutrients };
        var leftovers = new Switch { IsToggled = options.Leftovers };
        Grid Option(string text, Switch control)
        {
            SemanticProperties.SetDescription(control, text);
            return Pair(new Label { Text = text, VerticalOptions = LayoutOptions.Center, FontAttributes = FontAttributes.Bold }, control, true);
        }
        var goals = data.Days[0].Hints!.Goals;
        Body.Add(Panel(Heading("Set each day"), date, history, Pair(activity, priority), workout,
            Note("Choose a date to edit another day. Focus gives extra weight to an existing gram target. Your profile and exercise log stay the same.")));
        Body.Add(Panel(Heading("For every week"),
            Option("Favor familiar recipes", familiar),
            Note("Uses meals logged in the past 28 days. Workout and rest days favor meals from similar days."),
            Option("Use personal nutrient goals", nutrients),
            Note(goals.Length == 0 ? "Add personal nutrient goals in Progress to use this option." :
                string.Join(" · ", goals.Select(g => $"{g.Nutrient.Name} {(g.Maximum ? "≤ " : "")}{g.Amount:0.##} {g.Nutrient.Unit}"))),
            Option("Plan available leftovers", leftovers),
            Note("Offer up to one serving at lunch or dinner. Reservations start when you save the draft. Ingredient checks can exclude some batches.")));
        Body.Add(Tap("Apply and regenerate", async () =>
        {
            Capture();
            WeekSettings settings = new(new(familiar.IsToggled, nutrients.IsToggled, leftovers.IsToggled), dates);
            if (!await Task.Run(() => diary.SaveWeekSettings(data.Range, original, settings)))
            {
                await DisplayAlertAsync("Preferences changed", "Reopen the planner to see the latest changes.", "Close");
                return;
            }
            applied();
            await Navigation.PopAsync();
        }, true));
        Body.Add(Note("Locked meals stay in place. You can review the week before saving meals."));
    }
}

internal sealed class PrepWeekPage : PlannerSheet
{
    private readonly DiaryStore diary;
    private readonly MealPlanWeek week;
    private int version;

    internal PrepWeekPage(DiaryStore diary, MealPlanWeek week) : base("Batch cooking")
    {
        this.diary = diary;
        this.week = week;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int current = ++version;
        Body.Clear();
        Body.Add(Heading(week.DateRange));
        Body.Add(Note("Saved recipe portions in your draft, grouped for one cook. Reserved leftovers and individual ingredients are excluded. Cooking does not log meals or change your plan."));
        try
        {
            var today = DailyNavigation.Today;
            var groups = await Task.Run(() => PrepBatch.From(diary.ReadSmartWeek(week, today)));
            if (current != version) return;
            if (groups.Length == 0) Body.Add(Panel(Heading("No batches yet"), Note("Save a recipe to this week’s draft to get started.")));
            foreach (var group in groups)
            {
                var details = Note(string.Join("\n", group.Meals.Select(e => $"{e.Day:ddd d} · {e.Meal} · {e.PortionDescription}")));
                if (group.Scaled is not { } batch)
                {
                    Body.Add(Panel(Heading(group.Name), details, Note("Recipe missing or changed. Review these meals before cooking.")));
                    continue;
                }
                Body.Add(Panel(Heading(group.Name), details, new Label { Text = batch.Yield, FontAttributes = FontAttributes.Bold },
                    new Label { Text = string.Join("\n", batch.Ingredients.Select(i => $"{i.Name} · {i.Portion}")) },
                    Tap("Review and cook", () => Navigation.PushAsync(new CookRecipePage(diary, batch.Id, batch.Servings)))));
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t load batches", "Reopen the planner and try again.", "Close");
        }
    }
}
