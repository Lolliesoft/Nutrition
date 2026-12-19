using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WeekPlanningPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly WeekPlanning plan;
    private readonly List<Button> days = [];
    private TargetTemplate[] templates;
    private int mask = 1;
    private int Repeat => Math.Max(1, Duration.SelectedIndex + 1);
    private bool busy;

    internal WeekPlanningPage(DiaryStore diary, WeekPlanning plan, RecapData? recap = null)
    {
        this.diary = diary;
        this.plan = plan;
        templates = plan.Templates;
        InitializeComponent();
        ProfileKeyboard.Attach(this, Editor);
        var start = plan.Period.First;
        Title = plan.IsDay ? "Day targets" : "Week targets";
        Existing.Text = plan.Existing != null ? "Custom targets scheduled" :
            plan.IsDay && plan.Weeks.Any(w => w.Period.First <= start) ? "Using week targets" : "Using Profile targets";
        Active.IsVisible = plan.Active != null;
        Active.Text = plan.Active == null ? "" : $"Current custom week ends {plan.Active.Period.Last:MMM d}.";
        ScopeHint.Text = plan.IsDay
            ? "Select days starting with this date. Each highlighted weekday repeats for the duration you choose."
            : "Use the same daily targets for each week. Custom days keep their own settings.";
        Weekdays.IsVisible = plan.IsDay;
        if (plan.IsDay)
        {
            for (int i = 0; i < 7 && start.DayNumber + i <= DateOnly.MaxValue.DayNumber; i++)
            {
                int bit = 1 << i;
                var date = start.AddDays(i);
                var button = new Button { Text = date.ToString("ddd"), FontSize = 12, LineBreakMode = LineBreakMode.WordWrap,
                    Padding = 0, MinimumWidthRequest = 0, AutomationId = "Apply" + date.DayOfWeek };
                button.Clicked += (_, _) => { mask ^= bit; Update(); };
                days.Add(button);
                Weekdays.Add(button, i, 0);
            }
        }
        Duration.ItemsSource = Enumerable.Range(1, WeekPlanning.MaxWeeks)
            .Select(i => i == 1 ? "1 week" : $"{i} weeks").ToArray();
        Duration.SelectedIndex = 0;
        WaterSwitch.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        FoodSwitch.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        Recap.IsVisible = recap != null;
        if (recap != null)
        {
            SourceDates.Text = $"{recap.Period.Label} · daily averages";
            Averages.Text = string.Join("\n", recap.Stats().Where(s => s.HasReadings)
                .Select(s => $"{s.Name}   ·   {s.Value} · {s.Coverage}" + (s.Section == RecapSections.Workouts ? " (total)" : "")));
            if (Averages.Text.Length == 0) Averages.Text = "No complete totals recorded.";
        }
        ActivityCard.IsVisible = !plan.IsDay;
        ActivityHint.Text = $"Start on {start:MMM d} or choose a date. These goals save separately and continue until the next change.";
        var fallback = plan.Fallback;
        string origin = plan.IsDay ? $"On {start:MMM d} without a day override" : "Profile";
        ProfileWater.Text = origin + (fallback.Water is int amount ? $" · {plan.Unit.Format(amount)}" : " · No water target");
        ProfileFood.Text = origin + (fallback.Targets is { HasValues: true } profile ?
            $" · {Nutrition.FormatCalories(profile.Calories)}\nProtein {Nutrition.FormatGrams(profile.Protein)} · Carbs {Nutrition.FormatGrams(profile.Carbs)} · Fat {Nutrition.FormatGrams(profile.Fat)}"
            : " · No nutrition targets");
        Water.Placeholder = $"Daily water ({plan.Unit.Symbol()})";
        SemanticProperties.SetDescription(Water, Water.Placeholder);
        CancelPlan.Text = plan.IsDay ? "Remove selected day targets" : "Remove selected week targets";
        Save.Text = plan.IsDay ? "Save day targets" : "Save week targets";
        LoadValues(plan.Existing);
    }

    private void LoadValues(DayPlan? values)
    {
        var selected = values is { } custom ? TargetDate.Apply(plan.Fallback, custom) : plan.Fallback;
        Water.Text = selected.Water is int number ? plan.Unit.Input(number) : null;
        Targets.Load(selected.Targets, split: selected.Split);
        FoodSwitch.IsToggled = values?.Targets.HasValues == true;
        WaterSwitch.IsToggled = values?.Water != null;
        Update();
    }

    private void Changed(object? sender, ToggledEventArgs e) => Update();
    private void DurationChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        Water.IsVisible = WaterSwitch.IsToggled;
        Targets.IsVisible = BlankHint.IsVisible = FoodSwitch.IsToggled;
        SaveTemplate.IsEnabled = FoodSwitch.IsToggled || WaterSwitch.IsToggled;
        Templates.Text = templates.Length == 0 ? "Templates" : $"Templates ({templates.Length})";
        Error.IsVisible = false;
        for (int i = 0; i < days.Count; i++)
        {
            bool on = (mask & (1 << i)) != 0;
            days[i].SetDynamicResource(Button.BackgroundColorProperty, on ? "Accent" : "CardSurface");
            days[i].SetDynamicResource(Button.TextColorProperty, on ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(days[i], plan.Period.First.AddDays(i).ToString("dddd, MMM d") + (on ? ", selected" : ""));
        }

        DateOnly[] dates = [];
        Dates.Text = plan.IsDay ? plan.Period.First.ToString("ddd, MMM d, yyyy") : plan.Period.Label;
        try
        {
            dates = plan.Selection(Repeat, mask);
            var span = new ReviewPeriod(dates[0], plan.IsDay ? dates[^1] : dates[^1].AddDays(6));
            if (!plan.IsDay) Dates.Text = span.Label;
            int replaced = plan.ExistingCount(dates), kept = plan.PreservedDays(dates);
            Preview.Text = (plan.IsDay ? (dates.Length == 1 ? $"1 date · {dates[0]:ddd, MMM d}" : $"{dates.Length} dates · {span.Label}")
                : $"{span.Count} days") + (replaced > 0 ? $" · Replaces {replaced} existing {(replaced == 1 ? "plan" : "plans")}" : "")
                + (kept > 0 ? $" · Keeps {kept} custom {(kept == 1 ? "day" : "days")}" : "");
        }
        catch (ArgumentException) { Preview.Text = mask == 0 ? "Select one or more days." : "Choose a shorter range."; }
        CancelPlan.IsVisible = dates.Length > 0 && plan.ExistingCount(dates) > 0;
        Save.IsEnabled = SaveTemplate.IsEnabled && dates.Length > 0;
        Save.Opacity = Save.IsEnabled ? 1 : .45;
    }

    private async void ActivityClicked(object? sender, EventArgs args)
    {
        if (busy) return;
        busy = true;
        try
        {
            var history = await Task.Run(() => diary.ReadActivityHistory());
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new ActivityGoalsPage(diary, history, plan.Period.First));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        { ShowError("Couldn't read your activity goals. Try again."); }
        finally { busy = false; }
    }

    private DayPlan? ReadValues()
    {
        DiaryTargets food = default;
        if (FoodSwitch.IsToggled)
        {
            if (!Targets.TryRead(out food, out var error)) { ShowError(error); return null; }
            if (!food.HasValues) { ShowError("Enter a nutrition target or switch off calories and macros."); return null; }
        }
        int? water = null;
        if (WaterSwitch.IsToggled)
        {
            if (!plan.Unit.TryRead(Water.Text, WaterEntry.MaxMillilitres, out var ml))
            { ShowError($"Enter a water target up to {plan.Unit.Format(WaterEntry.MaxMillilitres)}."); return null; }
            water = (int)ml;
        }
        return new DayPlan(food, water, FoodSwitch.IsToggled ? Targets.Split : null);
    }

    private string Describe(DayPlan values)
    {
        var t = values.Targets;
        return (t.HasValues ? $"{Nutrition.FormatCalories(t.Calories)} · Protein {Nutrition.FormatGrams(t.Protein)} · Carbs {Nutrition.FormatGrams(t.Carbs)} · Fat {Nutrition.FormatGrams(t.Fat)}"
            : "Nutrition follows the underlying plan") + "\n" +
            (values.Water is int ml ? $"Water · {plan.Unit.Format(ml)}" : "Water follows the underlying plan");
    }

    private async void TemplatesClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        if (templates.Length == 0)
        {
            await DisplayAlertAsync("Target templates", "Set water or nutrition, then tap Save as template. You can reuse targets for a training day, a rest day or a week.", "OK");
            return;
        }
        busy = true;
        try
        {
            var choices = templates.Select((t, i) => $"{i + 1}. {t.Name}").ToArray();
            var choice = await DisplayActionSheetAsync("Your templates", "Cancel", null, choices);
            int index = Array.IndexOf(choices, choice);
            if (index < 0) return;
            var item = templates[index];
            var action = await DisplayActionSheetAsync(item.Name, "Cancel", "Delete", "Use template");
            if (action == "Use template")
            {
                LoadValues(item.Values);
                Note($"Loaded {item.Name}\n{Describe(item.Values)}\nSave to apply to the selected dates.");
            }
            else if (action == "Delete" && await DisplayAlertAsync($"Delete {item.Name}?", "Scheduled targets will stay the same.", "Delete", "Cancel"))
                await ChangeTemplateAsync(item.Name, item, null);
        }
        finally { busy = false; }
    }

    private async void SaveTemplateClicked(object? sender, EventArgs e)
    {
        if (busy || ReadValues() is not { } values) return;
        busy = true;
        try
        {
            var name = (await DisplayPromptAsync("Save as template", "Reuse these targets without changing any scheduled dates.",
                "Save", "Cancel", "Training day", TargetTemplate.MaxLength))?.Trim();
            if (name == null) return;
            if (name.Length == 0) { ShowError("Enter a template name."); return; }
            var existing = templates.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing != null && !await DisplayAlertAsync($"Replace {existing.Name}?", "Scheduled targets will stay the same.", "Replace", "Cancel")) return;
            await ChangeTemplateAsync(name, existing, values);
        }
        finally { busy = false; }
    }

    private async Task ChangeTemplateAsync(string name, TargetTemplate? existing, DayPlan? values)
    {
        try
        {
            templates = await Task.Run(() => diary.ChangeTargetTemplate(name, existing, values));
            Update();
            Note(values.HasValue ? $"Saved {name}. Calendar unchanged." : $"Deleted {name}.");
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        { ShowError(ex is InvalidOperationException or ArgumentException ? ex.Message : "Couldn't update templates. Try again."); }
    }

    private void Note(string text) { TemplateNote.Text = text; TemplateNote.IsVisible = true; }

    private async void SaveClicked(object? sender, EventArgs args)
    {
        if (!busy && ReadValues() is { } values) await CommitAsync(values);
    }

    private async void RemoveClicked(object? sender, EventArgs args) => await CommitAsync(null);

    private async Task CommitAsync(DayPlan? change)
    {
        if (busy) return;
        busy = true;
        Editor.IsEnabled = Save.IsEnabled = false;
        try
        {
            int repeat = Repeat, selected = mask;
            var dates = plan.Selection(repeat, selected);
            string type = plan.IsDay ? "day" : "week";
            string title = (change.HasValue ? "Save " : "Remove ") + type + " targets?";
            var preview = plan.IsDay ? string.Join(", ", dates.TakeWhile(d => d.DayNumber - plan.Period.First.DayNumber < 7)
                .Select(d => d.ToString("ddd, MMM d"))) +
                (repeat > 1 ? $"\nRepeating for {repeat} weeks through {dates[^1]:MMM d, yyyy}" : "") : Dates.Text;
            int removed = plan.ExistingCount(dates);
            string changes = change.HasValue ? Describe(change.Value) :
                $"Remove {removed} saved {type} {(removed == 1 ? "plan" : "plans")}. Other targets stay in place.";
            string count = change.HasValue && (dates.Length > 1 || removed > 0) ? $"\n{Preview.Text}" : "";
            if (!await DisplayAlertAsync(title, $"{preview}{count}\n\n{changes}",
                    change.HasValue ? "Save" : "Remove", "Cancel")) return;
            await Task.Run(() => diary.SaveTargetSchedule(plan, change, repeat, selected));
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        { ShowError(ex is InvalidOperationException or ArgumentException ? ex.Message : "Couldn’t save these targets. Check the values and try again."); }
        finally { busy = false; Editor.IsEnabled = Save.IsEnabled = true; }
    }

    private void ShowError(string text) { Error.Text = text; Error.IsVisible = true; }
}
