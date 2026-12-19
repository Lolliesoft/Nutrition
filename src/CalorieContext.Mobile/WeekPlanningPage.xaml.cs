using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class WeekPlanningPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly WeekPlanning plan;
    private bool busy;

    internal WeekPlanningPage(DiaryStore diary, WeekPlanning plan, RecapData recap)
    {
        this.diary = diary;
        this.plan = plan;
        InitializeComponent();
        ProfileKeyboard.Attach(this, Editor);
        Dates.Text = plan.Period.Label;
        Existing.Text = plan.Saved == null ? "Using Profile targets" : "Custom targets scheduled";
        WaterSwitch.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        FoodSwitch.SetDynamicResource(Switch.OnColorProperty, "WaterAccent");
        CancelPlan.IsVisible = plan.Saved != null;
        Active.IsVisible = plan.Active != null;
        Active.Text = plan.Active == null ? "" : $"Current custom week ends {plan.Active.Period.Last:MMM d}.";
        SourceDates.Text = $"{recap.Period.Label} · daily averages";
        Averages.Text = string.Join("\n", recap.Stats().Where(s => s.HasReadings)
            .Select(s => $"{s.Name}   {s.Value} · {s.Coverage}" + (s.Section == RecapSections.Workouts ? " (total)" : "")));
        if (Averages.Text.Length == 0) Averages.Text = "No complete totals recorded.";
        ActivityHint.Text = $"Start on {plan.Period.First:MMM d} or choose a date. These goals save separately and continue until the next change.";
        var selected = plan.Saved?.Apply(plan.Profile) ?? plan.Profile;
        ProfileWater.Text = plan.Profile.Water is int amount ? $"Profile · {plan.Unit.Format(amount)} per day" : "No Profile water target";
        Water.Text = selected.Water is int number ? plan.Unit.Input(number) : null;
        Water.Placeholder = $"Daily water ({plan.Unit.Symbol()})";
        SemanticProperties.SetDescription(Water, Water.Placeholder);
        ProfileFood.Text = plan.Profile.Targets is { HasValues: true } profile ?
            $"Profile · {Nutrition.FormatCalories(profile.Calories)}\nProtein {Nutrition.FormatGrams(profile.Protein)} · Carbs {Nutrition.FormatGrams(profile.Carbs)} · Fat {Nutrition.FormatGrams(profile.Fat)}"
            : "No Profile targets";
        Targets.Load(selected.Targets, split: selected.Split);
        FoodSwitch.IsToggled = plan.Saved?.Values.Targets.HasValues == true;
        WaterSwitch.IsToggled = plan.Saved?.Values.Water != null;
        Update();
    }

    private void Changed(object? sender, ToggledEventArgs e) => Update();

    private void Update()
    {
        Water.IsVisible = WaterSwitch.IsToggled;
        Targets.IsVisible = BlankHint.IsVisible = FoodSwitch.IsToggled;
        Save.IsEnabled = FoodSwitch.IsToggled || WaterSwitch.IsToggled;
        Save.Opacity = Save.IsEnabled ? 1 : .45;
        Error.IsVisible = false;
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

    private async void SaveClicked(object? sender, EventArgs args)
    {
        if (busy) return;
        DiaryTargets food = default;
        if (FoodSwitch.IsToggled)
        {
            if (!Targets.TryRead(out food, out var error)) { ShowError(error); return; }
            if (!food.HasValues) { ShowError("Enter at least one nutrition target or switch off calories and macros."); return; }
        }
        int? water = null;
        if (WaterSwitch.IsToggled)
        {
            if (!plan.Unit.TryRead(Water.Text, WaterEntry.MaxMillilitres, out var ml))
            { ShowError($"Enter a water target in {plan.Unit.Symbol()} up to {plan.Unit.Format(WaterEntry.MaxMillilitres)}."); return; }
            water = (int)ml;
        }
        await CommitAsync(new DayPlan(food, water, FoodSwitch.IsToggled ? Targets.Split : null));
    }

    private async void RemoveClicked(object? sender, EventArgs args) => await CommitAsync(null);

    private async Task CommitAsync(DayPlan? change)
    {
        if (busy) return;
        busy = true;
        Editor.IsEnabled = Save.IsEnabled = false;
        try
        {
            var title = change == null ? "Remove week targets?" : "Save week targets?";
            string food = change?.Targets is { HasValues: true } t
                ? $"{Nutrition.FormatCalories(t.Calories)} · Protein {Nutrition.FormatGrams(t.Protein)}\nCarbs {Nutrition.FormatGrams(t.Carbs)} · Fat {Nutrition.FormatGrams(t.Fat)}"
                : "Calories and macros from Profile";
            string water = change?.Water is int ml ? $"Water · {plan.Unit.Format(ml)}" : "Water from Profile";
            if (!await DisplayAlertAsync(title, $"{plan.Period.Label}\n{food}\n{water}\n\nActivity and sleep goals stay separate.",
                change == null ? "Remove" : "Save", "Cancel")) return;
            await Task.Run(() => diary.SaveWeekTargets(plan, change));
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        { ShowError(ex is InvalidOperationException ? ex.Message : "Couldn’t save these targets. Check the values and try again."); }
        finally { busy = false; Editor.IsEnabled = true; Save.IsEnabled = FoodSwitch.IsToggled || WaterSwitch.IsToggled; }
    }

    private void ShowError(string text) { Error.Text = text; Error.IsVisible = true; }
}
