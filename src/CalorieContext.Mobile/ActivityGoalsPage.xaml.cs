using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record ActivityGoalPeriod(DateOnly? Start, DateOnly? Through, ActivityGoals Goals, DateOnly Today)
{
    public string Status => Start > Today ? "Scheduled" : Through < Today ? "Previous" : "Current";
    public string Dates => (Start, Through) switch
    {
        ({ } from, { } last) when from == last => $"{from:MMM d, yyyy}",
        ({ } from, { } last) => $"{from:MMM d, yyyy} – {last:MMM d, yyyy}",
        ({ } from, null) => $"From {from:MMM d, yyyy}",
        (null, { } last) => $"Through {last:MMM d, yyyy}",
        _ => "No start date recorded"
    };
    public bool CanReview => Start.HasValue;
    public string ReviewLabel => $"Review goals from {Start:MMM d, yyyy}";
    public string Amounts => Describe(Goals);

    internal static string Describe(ActivityGoals goals)
    {
        List<string> values = [];
        if (goals.Steps is int steps) values.Add($"{steps:N0} steps");
        if (goals.Kilometres is double km) values.Add($"{km:0.##} km");
        if (goals.ActiveKcal is int kcal) values.Add($"{kcal:N0} active kcal");
        if (goals.SleepMinutes is int sleep) values.Add($"{HealthValue.Duration(TimeSpan.FromMinutes(sleep))} sleep");
        var daily = values.Count == 0 ? "No daily goals" :
            string.Join("\n", values.Chunk(2).Select(row => string.Join("  ·  ", row)));
        return daily + "\nWeekly · " + (goals.Weekly?.Description ?? "No workout goals");
    }
}

public partial class ActivityGoalsPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly ActivityGoalHistory history;
    private DateOnly selected;

    internal ActivityGoalsPage(DiaryStore diary, ActivityGoalHistory history, DateOnly? date = null)
    {
        this.diary = diary;
        this.history = history;
        InitializeComponent();
        ProfileKeyboard.Attach(this, Editor);
        ProfileKeyboard.SetOrder(Steps, Distance, Energy, Hours, Minutes);
        ProfileKeyboard.SetOrder(WeeklyMinutes, WeeklySessions, WeeklyRunning);
        ProfileKeyboard.SetOrder(Included, Cap);
        selected = date ?? DailyNavigation.Today;
        StartDay.Date = selected.ToDateTime(TimeOnly.MinValue);
        StartDay.DateSelected += DateChanged;
        DisplayDate(selected, false);
        var goals = history.On(DailyNavigation.Today);
        BudgetSource.ItemsSource = new[] { "Health Connect", "Saved workouts" };
        BudgetSource.SelectedIndex = goals.Allowance?.UseSavedWorkouts == true ? 1 : 0;
        Included.Text = goals.Allowance?.IncludedKcal.ToString();
        Cap.Text = goals.Allowance?.MaxExtraKcal.ToString();
        Adjust.IsToggled = Rule.IsVisible = goals.Allowance != null;
    }

    private string Range(DateOnly start)
    {
        var next = history.Dates.FirstOrDefault(date => date > start);
        return next == default ? $"From {start:MMM d, yyyy}" : $"{start:MMM d, yyyy} through {next.AddDays(-1):MMM d, yyyy}";
    }

    private void DisplayDate(DateOnly day, bool keepEdits)
    {
        var previous = history.On(selected);
        var goals = history.On(day);
        selected = day;
        if (StartDay.Date != day.ToDateTime(TimeOnly.MinValue)) StartDay.Date = day.ToDateTime(TimeOnly.MinValue);
        static bool Same(Entry field, string? before) => (field.Text ?? "").Trim() == (before ?? "");
        if (!keepEdits || Same(Steps, previous.Steps?.ToString())) Steps.Text = goals.Steps?.ToString();
        if (!keepEdits || Same(Distance, previous.Kilometres?.ToString())) Distance.Text = goals.Kilometres?.ToString();
        if (!keepEdits || Same(Energy, previous.ActiveKcal?.ToString())) Energy.Text = goals.ActiveKcal?.ToString();
        if (!keepEdits || Same(Hours, (previous.SleepMinutes / 60)?.ToString()) && Same(Minutes, (previous.SleepMinutes % 60)?.ToString()))
        {
            Hours.Text = (goals.SleepMinutes / 60)?.ToString();
            Minutes.Text = (goals.SleepMinutes % 60)?.ToString();
        }
        if (!keepEdits || Same(WeeklyMinutes, previous.Weekly?.Minutes?.ToString())) WeeklyMinutes.Text = goals.Weekly?.Minutes?.ToString();
        if (!keepEdits || Same(WeeklySessions, previous.Weekly?.Sessions?.ToString())) WeeklySessions.Text = goals.Weekly?.Sessions?.ToString();
        if (!keepEdits || Same(WeeklyRunning, previous.Weekly?.RunningKm?.ToString())) WeeklyRunning.Text = goals.Weekly?.RunningKm?.ToString();
        var today = DailyNavigation.Today;
        var scheduled = history.Dates.FirstOrDefault(date => date > day);
        Period.Text = scheduled != default ? $"Next saved change on {scheduled:MMM d, yyyy}. Daily and weekly goals update separately."
            : day > today ? "Earlier dates will keep their goals."
            : day < today ? "This update will also apply to earlier reports." : "Changes start today. Earlier days stay the same.";
        CancelSchedule.IsVisible = day > today && history.Dates.Contains(day);
        Save.Text = day > today ? "Schedule goals" : "Save goals";
        Error.IsVisible = false;
    }

    private void DateChanged(object? sender, DateChangedEventArgs e)
    {
        if (StartDay.Date is DateTime date && DateOnly.FromDateTime(date) != selected)
            DisplayDate(DateOnly.FromDateTime(date), true);
    }

    private void TodayClicked(object? sender, EventArgs e) => DisplayDate(DailyNavigation.Today, true);

    private void HistoryClicked(object? sender, EventArgs e) => ShowHistory(!HistoryList.IsVisible);

    private void ShowHistory(bool visible)
    {
        if (visible)
        {
            var today = DailyNavigation.Today;
            var rows = new List<ActivityGoalPeriod>();
            DateOnly? through = null;
            foreach (var start in history.Dates.Reverse())
            {
                rows.Add(new(start, through, history.On(start), today));
                through = start == DateOnly.MinValue ? null : start.AddDays(-1);
            }
            if (rows.Count == 0 || through != null && (through >= today || history.Baseline.Daily != new ActivityGoals() || history.Baseline.Weekly != null))
                rows.Add(new(null, through, history.Baseline, today));
            HistoryList.ItemsSource = rows;
        }
        HistoryList.IsVisible = visible;
        Editor.IsVisible = Actions.IsVisible = !visible;
        SectionTitle.Text = visible ? "Goal history" : "Your goals";
        HistoryButton.Text = visible ? "Edit goals" : "Goal history";
    }

    protected override bool OnBackButtonPressed()
    {
        if (!HistoryList.IsVisible) return base.OnBackButtonPressed();
        ShowHistory(false);
        return true;
    }

    private async void ReviewClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: ActivityGoalPeriod { Start: { } start } }) return;
        var current = history.On(selected);
        if ((!ActivityGoals.TryRead(Steps.Text, Distance.Text, Energy.Text, Hours.Text, Minutes.Text,
                false, "", "", out var fields, out _) || fields != current.Daily ||
            !WeeklyWorkoutGoals.TryRead(WeeklyMinutes.Text, WeeklySessions.Text, WeeklyRunning.Text, out var weekly, out _) ||
            weekly != current.Weekly) &&
            !await DisplayAlertAsync("Load saved goals?", "This will replace unsaved daily and weekly edits.", "Load", "Keep editing"))
        {
            ShowHistory(false);
            return;
        }
        ShowHistory(false);
        DisplayDate(start, false);
        await Editor.ScrollToAsync(0, 0, false);
    }

    private async void CancelScheduleClicked(object? sender, EventArgs e)
    {
        var start = selected;
        if (start <= DailyNavigation.Today || !Save.IsEnabled) return;
        var prior = ActivityGoalPeriod.Describe(history.On(start.AddDays(-1)));
        if (!await DisplayAlertAsync("Cancel scheduled change?",
                $"{Range(start)}\n{prior}\n\nThis cancels all changes on this date. The earlier goals above will continue. Unsaved edits will be discarded.", "Cancel change", "Keep schedule")) return;
        await SaveAsync(() => diary.CancelScheduledActivityGoals(start, history));
    }

    private void AdjustmentChanged(object? sender, ToggledEventArgs e) => Rule.IsVisible = e.Value;

    private void SourceChanged(object? sender, EventArgs e)
    {
        SourceHint.Text = BudgetSource.SelectedIndex == 1
            ? "Uses saved check-ins, including linked workouts. Works offline. Missing active calories or possible duplicate sessions pause the adjustment."
            : "Uses a single daily total. Allow active calories and turn on automatic refresh in Health Connect. Saved sessions won’t be added on top.";
    }

    private void PreviewRule(object? sender, TextChangedEventArgs e)
    {
        if (RuleExample == null) return;
        RuleExample.Text = ActivityGoals.TryRead(null, null, null, null, null, true, Included.Text, Cap.Text,
            out var sample, out _) && sample.Allowance is { } allowance
            ? $"Example · 500 active kcal would add {allowance.Calculate(500):N0} kcal."
            : "Enter both amounts to see an example.";
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (!Save.IsEnabled) return;
        if (!ActivityGoals.TryRead(Steps.Text, Distance.Text, Energy.Text, Hours.Text, Minutes.Text,
            Adjust.IsToggled, Included.Text, Cap.Text, out var goals, out var message) ||
            !WeeklyWorkoutGoals.TryRead(WeeklyMinutes.Text, WeeklySessions.Text, WeeklyRunning.Text, out var weekly, out message))
        {
            Error.Text = message;
            Error.IsVisible = true;
            SemanticScreenReader.Default.Announce(message);
            return;
        }
        if (StartDay.Date == null)
        {
            Error.Text = "Choose a start date.";
            Error.IsVisible = true;
            return;
        }
        var start = selected;
        goals = goals with { Weekly = weekly, Allowance = goals.Allowance is { } rule
            ? rule with { UseSavedWorkouts = BudgetSource.SelectedIndex == 1 } : null };
        var before = history.On(start);
        bool globalChange = goals.Allowance != history.On(DailyNavigation.Today).Allowance;
        bool targetsChanged = goals.Daily != before.Daily || goals.Weekly != before.Weekly;
        if (!targetsChanged && start > DailyNavigation.Today && !globalChange)
        {
            Error.Text = "These goals already apply on that date. Change a target to schedule an update.";
            Error.IsVisible = true;
            return;
        }
        if (start != DailyNavigation.Today && (targetsChanged || globalChange))
        {
            string notice = start < DailyNavigation.Today ? "Earlier reports will reflect this correction." : "Earlier dates will keep their goals.";
            if (globalChange) notice += "\nCalorie adjustments apply immediately.";
            if (!await DisplayAlertAsync(!targetsChanged ? "Update calorie adjustment?" : start < DailyNavigation.Today ? "Update previous goals?" : "Schedule goals?",
                $"{Range(start)}\n{ActivityGoalPeriod.Describe(goals)}\n\n{notice}\nDaily and weekly goals stay in effect until their own next change.", "Confirm", "Cancel")) return;
        }
        await SaveAsync(() => diary.SaveActivityGoals(goals, start, history));
    }

    private async Task SaveAsync(Action write)
    {
        if (!Save.IsEnabled) return;
        Save.IsEnabled = Editor.IsEnabled = HistoryButton.IsEnabled = false;
        try
        {
            await Task.Run(write);
            if (Navigation.NavigationStack.LastOrDefault() == this) await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException)
        {
            Error.Text = error is InvalidOperationException ? error.Message : "Couldn’t save your goals. Please try again.";
            Error.IsVisible = true;
        }
        finally { Save.IsEnabled = Editor.IsEnabled = HistoryButton.IsEnabled = true; }
    }
}
