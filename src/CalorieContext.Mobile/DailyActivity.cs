namespace CalorieContext.Mobile;

// Diary energy is independent of the optional, permission-scoped Health Connect aggregate.
internal sealed record SavedActivityDay(WorkoutEnergy Energy, bool PossibleOverlap)
{
    internal double? CompleteKcal => !PossibleOverlap && Energy.Known == Energy.Sessions ? Energy.ActiveKcal : null;

    internal static SavedActivityDay From(WorkoutEntry[] entries)
    {
        var energy = WorkoutEnergy.Create(entries);
        return new(energy, energy.PossibleOverlap);
    }

    internal static bool HasOverlap(WorkoutEntry[] entries)
    {
        var timed = entries.Where(w => w.Start.HasValue && w.End.HasValue).OrderBy(w => w.Start).ToArray();
        bool overlap = timed.Zip(timed.Skip(1), (previous, next) => previous.End > next.Start).Any(value => value);
        // Use the same possible-match rule as Check-in. A linked manual entry is one row.
        if (!overlap && timed.Length > 0)
            overlap = entries.Any(w => w.Key == null && ActivityCalories.SimilarWatches(timed, w.Activity).Length != 0);
        return overlap;
    }
}

internal sealed record DailyActivity(DateOnly Day, ActivityGoals Goals, SavedActivityDay Saved)
{
    internal ActivityBalance Balance(DiaryProgress food, DateOnly today, HealthRead? reading)
    {
        var rule = Goals.Allowance;
        var connected = ActivityAllowance.ConnectedKcal(reading);
        // With adjustments off, prefer a measured daily total when it is available. Once
        // enabled the chosen source is fixed. A missing reading cannot switch the rule.
        bool workouts = rule?.UseSavedWorkouts ?? !connected.HasValue;
        double? active = workouts ? Saved.CompleteKcal : connected;
        bool eligible = Day == today && food.HasTarget;
        int? credit = eligible ? rule?.Calculate(active) : null;
        double? eaten = food.Logged is { EntryCount: > 0, IsComplete: true } ? food.Logged.Subtotal : null;
        string source = workouts ? "Saved workouts" : "Health Connect";
        string? issue = !workouts ? active == null ? "No daily active calories from Health Connect." : null :
            Saved.PossibleOverlap ? "Check saved workouts for overlapping sessions." :
            Saved.Energy.Sessions == 0 ? "No saved workouts." :
            active == null ? Saved.Energy.Coverage : null;
        string status = rule == null ? "Budget adjustment off" : Day != today ? "Adjustments apply to today only" :
            !food.HasTarget ? "Set a calorie target in Profile" : credit.HasValue ? $"+{credit:N0} kcal to budget" : "Budget unchanged";
        string details = rule == null ? "To adjust today’s calorie budget, choose one source in Activity & sleep goals." :
            $"{rule.SourceName} · {rule.IncludedKcal:N0} kcal already included · {rule.MaxExtraKcal:N0} kcal daily limit";
        if (credit.HasValue) details += $"\n{food.Target:N0} base + {credit:N0} extra = {food.Target + credit:N0} kcal today";
        return new(source, active, eaten, credit, status, details, issue,
            Day <= today && (Saved.Energy.Sessions > 0 || connected.HasValue || rule != null && Day == today));
    }
}

internal sealed record ActivityBalance(string Source, double? Active, double? Eaten, int? Credit,
    string Status, string Details, string? Issue, bool Visible)
{
    internal double? Net => Eaten - Active;
    internal string ActiveText => Active.HasValue ? WorkoutEnergy.Amount(Active.Value) : "—";
    internal string NetText => Net is double net ? (Math.Round(net) == 0 ? "0" : net.ToString("N0")) : "—";
    internal string Explanation => $"{Source} · {Status}\n{Details}\n\n" +
        (Issue == null ? "" : Issue + "\n") +
        (Net.HasValue ? $"Food {Eaten:N0} − active {ActiveText} ≈ {NetText} net kcal." :
            "Net needs complete food and active calorie data.") +
        " Net uses logged food only. Resting energy and planned meals are excluded. The budget uses only the extra allowance.";
}
