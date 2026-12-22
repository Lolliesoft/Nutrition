using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class ComparisonDayRow(PlanComparisonDay day)
{
    internal PlanComparisonDay Day => day;
    public string Date => day.Day.ToString("ddd, MMM d");
    private readonly WeekAverage energy = day.Compare([SwapGoal.Calories])[0];
    public string Change => !day.HasFood ? "" : day.Planned.Count == 0 ? "No plan" :
        day.Actual.Count == 0 ? "Not logged" : energy.Change == "—" ? "Incomplete" : $"{energy.Change} kcal";
    public string Detail => !day.HasFood ? "No foods planned or logged" :
        $"{day.Source} · {energy.Before} → {energy.After} kcal";
}

internal sealed class ComparisonMealRow(MealComparison meal)
{
    public string Name => meal.Name;
    public string Status => meal.Status;
    public string Planned => "Planned · " + Calories(meal.Planned);
    public string Actual => "Actual · " + Calories(meal.Actual);
    public string DraftFoods => Describe(meal.Planned);
    public string LoggedFoods => Describe(meal.Actual);
    private static string Calories(DiaryEntry[] foods) =>
        Nutrition.FormatCalories(PlanComparisonDay.Complete(foods, SwapGoal.Calories));
    private static string Describe(DiaryEntry[] foods) => foods.Length == 0 ? "—" :
        string.Join("\n", foods.Select(f => f.Name + (f.PortionDescription is { } amount ? $" · {amount}" : "")));
}

public partial class PlanComparisonPage : ContentPage
{
    private readonly DiaryStore diary;
    private MealPlanWeek range;
    private PlanComparison? report;
    private PlanComparisonDay? selected;
    private bool busy;
    private double weekOffset;

    internal PlanComparisonPage(DiaryStore diary, MealPlanWeek range)
    {
        this.diary = diary;
        this.range = range;
        InitializeComponent();
        NutritionTable.UsePlanLabels();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!busy) await LoadAsync();
    }

    private async Task LoadAsync(string? message = null)
    {
        busy = true;
        Period.IsEnabled = Body.IsVisible = false;
        Range.Text = range.DateRange;
        Earlier.IsEnabled = range.First > DateOnly.MinValue;
        Later.IsEnabled = range.Last < DateOnly.MaxValue;
        Status.Text = "Loading comparison…";
        Status.IsVisible = true;
        try
        {
            report = await Task.Run(() => diary.ReadPlanComparison(range));
            BindableLayout.SetItemsSource(Days, report.Days.Select(d => new ComparisonDayRow(d)).ToArray());
            Show(report.Days.FirstOrDefault(d => d.Day == selected?.Day));
            Body.IsVisible = true;
            Status.Text = message;
            Status.IsVisible = message != null;
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            Status.Text = "Couldn’t load this week. Reopen the comparison to try again.";
        }
        finally { busy = false; Period.IsEnabled = true; }
    }

    private void Show(PlanComparisonDay? day)
    {
        if (report == null) return;
        selected = day;
        Period.IsVisible = Week.IsVisible = day == null;
        ToWeek.IsVisible = Detail.IsVisible = day != null;
        var rows = day == null ? report.Averages() : day.Compare(report.Fields);
        var energy = rows[0];
        Expected.Text = energy.Before;
        Logged.Text = energy.After;
        Difference.Text = energy.Change;
        NutritionTable.Show(rows);
        NutritionPanel.IsVisible = day?.HasFood ?? report.Days.Any(d => d.Paired);
        if (day == null)
        {
            int count = report.Days.Count(d => d.CanSave);
            Summary.Text = "Daily average · kcal";
            Coverage.Text = energy.Count == 0 ? "Log food on a planned day to compare calories. Both sides need complete calorie data."
                : $"{energy.Count} of {report.Days.Length} days with calories on both sides. Actual includes only logged foods.";
            NutritionHeading.Text = "Daily nutrient averages";
            Basis.Text = "Each row uses only the days with all values reported on both sides. Change is actual minus planned. A day may still have unlogged meals.";
            Explanation.Text = "A live draft follows your edits. Save a copy now or log a planned meal to save the full day’s draft automatically. Older plans already cleared from the planner can’t be recovered.";
            Save.IsVisible = count > 0;
            Save.Text = count == 1 ? "Save 1 draft day" : $"Save {count} draft days";
        }
        else
        {
            Summary.Text = $"{day.Day:dddd, MMM d} · kcal";
            Coverage.Text = day.HasFood ? $"{day.Source} · {day.Planned.Count} planned · {day.Actual.Count} logged" : "No foods planned or logged.";
            BindableLayout.SetItemsSource(Meals, day.Meals().Select(m => new ComparisonMealRow(m)).ToArray());
            NutritionHeading.Text = "Daily totals";
            Basis.Text = "Change is actual minus planned. A dash means there’s no food or a value is missing.";
            Explanation.Text = day.Saved.Count > 0
                ? "These portions stay as saved, even when you edit your draft or diary. Remove the copy to compare against a remaining draft."
                : day.CanSave ? "Save the current draft for comparison before you change it. This leaves your diary and shopping list alone."
                : "No comparison was saved for this day. Save a draft or log a planned meal to keep a copy.";
            Save.IsVisible = day.Planned.Count > 0;
            Save.Text = day.CanSave ? "Save this day" : "Remove comparison copy";
        }
    }

    private async void ChangeWeek(object? sender, EventArgs e)
    {
        if (busy) return;
        int first = sender == Earlier ? range.First.DayNumber - 7 : range.Last.DayNumber + 1;
        range = new(DateOnly.FromDayNumber(Math.Max(0, first)),
            DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, first + 6)));
        await LoadAsync();
        await Scroll.ScrollToAsync(0, 0, false);
    }

    private void DayClicked(object? sender, EventArgs e)
    {
        if (busy || selected != null || sender is not BindableObject { BindingContext: ComparisonDayRow item }) return;
        weekOffset = Scroll.ScrollY;
        Status.IsVisible = false;
        Show(item.Day);
        _ = Scroll.ScrollToAsync(0, 0, false);
    }

    private void BackToWeek(object? sender, EventArgs e)
    {
        if (busy) return;
        Status.IsVisible = false;
        Show(null);
        _ = Scroll.ScrollToAsync(0, weekOffset, false);
    }

    protected override bool OnBackButtonPressed()
    {
        if (selected == null) return base.OnBackButtonPressed();
        BackToWeek(this, EventArgs.Empty);
        return true;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (report == null || busy) return;
        var current = report;
        bool remove = selected?.Saved.Count > 0;
        if (!remove && !await PremiumAccess.RequireAsync(this, PremiumFeature.Meals)) return;
        var dates = selected == null ? current.Days.Where(d => d.CanSave).Select(d => d.Day) : [selected.Day];
        var names = string.Join(", ", dates.Select(d => d.ToString("MMM d")));
        busy = true;
        Save.IsEnabled = false;
        try
        {
            if (!await DisplayAlertAsync(remove ? "Remove comparison?" : "Save for comparison?", remove
                ? $"Remove the saved copy for {names}? Your diary and current draft will stay unchanged."
                : $"Keep the current drafts for {names}. Later edits won’t change these copies or overwrite earlier plans.",
                remove ? "Remove" : "Save", "Cancel")) return;
            var day = selected?.Day;
            bool done = await Task.Run(() => remove ? diary.TryForgetComparison(current, day!.Value) :
                diary.TrySaveComparison(current, day));
            await LoadAsync(!done ? "Plans changed. Please review the latest week." :
                remove ? "Comparison removed." : "Saved for comparison.");
            await Scroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Comparison", "Couldn’t save the change. Reopen the week and try again.", "OK");
        }
        finally { busy = false; Save.IsEnabled = true; }
    }
}
