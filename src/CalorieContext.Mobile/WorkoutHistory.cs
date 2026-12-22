using System.Globalization;

namespace CalorieContext.Mobile;

// These are aggregate readings for this source and this time interval. They remain separate
// from the diary's energy calculation and from the Health Connect allowance.
internal sealed record WorkoutDetails(string Source, string Kind, double? Metres, double? ActiveKcal, double? AverageBpm)
{
    internal const int SourceLimit = 120;

    internal static string SourceLabel(string name)
    {
        var clean = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0) return "Health Connect";
        if (clean.Length <= SourceLimit) return clean;
        return clean[..(char.IsHighSurrogate(clean[SourceLimit - 1]) ? SourceLimit - 1 : SourceLimit)];
    }

    internal bool Valid => Source.Length is > 0 and <= SourceLimit && Source == SourceLabel(Source) &&
        !string.IsNullOrWhiteSpace(Kind) && Kind.Length <= ActivityCheckIn.MaxNameLength && !Kind.Any(char.IsControl) &&
        Metres is null or (>= 0 and <= 100_000_000) && ActiveKcal is null or (>= 0 and <= 1_000_000) &&
        AverageBpm is null or (> 0 and <= 1000);

    internal static async Task<WorkoutDetails> ReadAsync(ConnectedWorkout session, IHealthDataProvider provider, CancellationToken token)
    {
        var window = new HealthDay(session.Start, session.End);
        async Task<double?> Aggregate(HealthMeasure metric)
        {
            token.ThrowIfCancellationRequested();
            var info = HealthMeasureInfo.All.Single(i => i.Metric == metric);
            if (!provider.Allowed(info)) return null;
            try
            {
                var result = await provider.ReadAsync(metric, window, session.Source.Id, token);
                if (result is not { Origins: [var origin] } || origin.Id != session.Source.Id ||
                    !double.IsFinite(result.Number) || result.Number < 0 || !provider.Allowed(info)) return null;
                return result.Number;
            }
            catch (Exception error) when (error is IOException or TimeoutException) { return null; }
        }

        var distance = await Aggregate(HealthMeasure.Distance);
        var active = await Aggregate(HealthMeasure.ActiveEnergy) / 1000;
        var pulse = await Aggregate(HealthMeasure.HeartRate);
        token.ThrowIfCancellationRequested();
        return new(SourceLabel(session.Source.Name), session.Name,
            distance <= 100_000_000 ? distance : null, active <= 1_000_000 ? active : null,
            pulse is > 0 and <= 1000 ? pulse : null);
    }

    internal bool StillAllowed(IHealthDataProvider provider) =>
        provider.CanReadWorkouts && HealthMeasureInfo.All.All(info => info.Metric switch
        {
            HealthMeasure.Distance when Metres != null => provider.Allowed(info),
            HealthMeasure.ActiveEnergy when ActiveKcal != null => provider.Allowed(info),
            HealthMeasure.HeartRate when AverageBpm != null => provider.Allowed(info),
            _ => true
        });

    public string Distance => Metres is double m ? (m >= 1000 ? $"{m / 1000:0.##} km" : $"{m:0.#} m") : "—";
    public string Energy => ActiveKcal is double kcal ? $"{kcal:N0} kcal" : "—";
    public string HeartRate => AverageBpm is double bpm ? $"{bpm:N0} bpm" : "—";
    internal string Pace(double minutes)
    {
        if (Metres is not > 0 || minutes <= 0) return "—";
        double seconds = Math.Round(minutes * 60000 / Metres.Value);
        return seconds is >= 1 and <= int.MaxValue ? $"{(int)seconds / 60}:{(int)seconds % 60:00} /km" : "—";
    }

    internal string Describe(double minutes) =>
        $"Distance   {Distance}\nElapsed pace   {Pace(minutes)}\nActive calories   {Energy}\nAvg. heart rate   {HeartRate}";
}

internal sealed record WorkoutEntry(ActivityCheckIn Activity, string? Key, DateTimeOffset? Start, DateTimeOffset? End,
    WorkoutDetails? Details)
{
    public string Name => Activity.Name;
    public string Duration => ActivityCheckIn.FormatMinutes(Activity.Minutes);
    // A linked watch reading supersedes a diary estimate, without altering the synced entry.
    internal double? ActiveKcal => Details?.ActiveKcal ??
        (Activity.Energy is { } value && CalorieContext.Core.EnergyBalance.IsActive(value.Method) ? value.Calories : null);
    public string CheckInCaption => Details?.ActiveKcal is double measured
        ? $"{Duration} · {measured:N0} active kcal · {Source}"
        : Key == null ? Activity.Details : $"{Activity.Details} · {Source}";
    internal string TimeRange => Start is { } start && End is { } end
        ? $"{start.LocalDateTime:t} – {end.LocalDateTime:t}" : "";
    public string Source => Details?.Source ?? (Key == null ? "Manual / diary" : "Health Connect");
    public string DateLabel => $"{Activity.Day:ddd, MMM d} · {Source}";
    public string Highlights => Details is { } detail
        ? string.Join("  ·  ", new[] { detail.Distance, detail.ActiveKcal.HasValue ? detail.Energy :
            Activity.Energy == null ? "—" : Activity.EnergyLabel, detail.HeartRate }.Where(x => x != "—"))
        : Activity.Energy == null ? "" : Activity.EnergyLabel;
    public string Accessibility => $"{Name}, {DateLabel}, {Duration}. {Highlights}. Open workout details";
    public bool HasHighlights => Highlights.Length > 0;
    internal string Category => WorkoutHistory.Category(Details?.Kind ?? Name);
    internal string Description
    {
        get
        {
            var heading = $"{Activity.Day:D}\n{Source} · {Duration}";
            if (Start is not { } start || End is not { } end)
                return $"{heading}\n{Activity.EnergyLabel}";
            double elapsed = (end - start).TotalMinutes;
            var timing = $"{start.LocalDateTime:g} – {end.LocalDateTime:t}";
            if (Details == null) return $"{heading}\n{timing}\n{Activity.EnergyLabel}\n\nReview the original workout to add details if it’s still available.";
            return $"{heading}\n{timing}\n{Details.Kind} · {ActivityCheckIn.FormatMinutes(elapsed)} elapsed\n\n" +
                Details.Describe(elapsed) + (Details.ActiveKcal == null && Activity.Energy != null ? $"\nDiary · {Activity.EnergyLabel}" : "") +
                "\n\nReadings cover the recorded interval. A dash means no value was available.";
        }
    }
}

internal sealed record WorkoutCategory(string Name, int Count, double Minutes, double Fraction)
{
    public string Label => $"{Name} · {Count}";
    public string Duration => ActivityCheckIn.FormatMinutes(Minutes);
}

internal sealed record WorkoutHistory(WorkoutEntry[] Entries)
{
    internal string Summary => $"{Entries.Length} {(Entries.Length == 1 ? "session" : "sessions")} · " +
        $"{ActivityCheckIn.FormatMinutes(Entries.Sum(e => e.Activity.Minutes))} logged";

    internal WorkoutCategory[] Breakdown()
    {
        double total = Entries.Sum(e => e.Activity.Minutes);
        return Entries.GroupBy(e => e.Category)
            .Select(g => new { Name = g.Key, Count = g.Count(), Minutes = g.Sum(e => e.Activity.Minutes) })
            .OrderByDescending(g => g.Minutes).ThenBy(g => g.Name)
            .Select(g => new WorkoutCategory(g.Name, g.Count, g.Minutes, total > 0 ? g.Minutes / total : 0)).ToArray();
    }

    internal static string Category(string name)
    {
        if (name.StartsWith("Water walking", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Water running", StringComparison.OrdinalIgnoreCase)) return "Other";
        foreach (string word in name.ToLowerInvariant().Split([' ', '-', '/', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            switch (word)
            {
                case "walk": case "walking": case "walks": return "Walking";
                case "run": case "running": case "jog": case "jogging": return "Running";
                case "ride": case "cycle": case "cycling": case "bike": case "biking": return "Cycling";
                case "swim": case "swimming": return "Swimming";
                case "strength": case "weightlifting": case "weights": return "Strength";
                case "hike": case "hiking": return "Hiking";
                case "hockey": return "Hockey";
                case "yoga": return "Yoga";
            }
        }
        return "Other";
    }

    // A watch generally names the sport without the Compendium pace suffix.
    // Only strip it from a recognized estimate, never from arbitrary diary text.
    internal static bool SameSport(ActivityCheckIn entry, string workoutName)
    {
        var saved = ActivityCalories.SavedPace(entry);
        var sport = saved?.Sport ?? entry.Name;
        if (sport.Equals(workoutName, StringComparison.OrdinalIgnoreCase)) return true;
        // Broad chart groups can include different sports. Avoid conflating field
        // hockey with ice hockey, or an upper-body ergometer with a bike ride.
        var category = Category(workoutName);
        if (category == "Hockey" && !sport.Equals("Hockey", StringComparison.OrdinalIgnoreCase) &&
            !workoutName.Equals("Hockey", StringComparison.OrdinalIgnoreCase)) return false;
        if (sport.Equals("Arm bike", StringComparison.OrdinalIgnoreCase)) return false;
        if (category != "Other") return category == Category(sport);
        return workoutName switch
        {
            "Baseball" or "Softball" => sport == "Baseball & softball",
            "Dancing" => saved?.Category == "Dance",
            "Skiing" => sport is "Downhill skiing" or "Cross-country skiing",
            "Paddling" => sport is "Canoeing" or "Kayaking" or "Paddleboarding",
            _ => false
        };
    }

    // An unclassified exercise session has no sport to compare. Flag a close
    // duration for review only; never link a session without explicit consent.
    internal static bool Similar(ActivityCheckIn entry, string sport, double minutes) =>
        sport == "Workout" ? Math.Abs(entry.Minutes - minutes) <= 1 :
        Math.Abs(entry.Minutes - minutes) <= Math.Max(2, minutes * 0.1) && SameSport(entry, sport);

    internal static bool Similar(ActivityCheckIn entry, ConnectedWorkout workout) =>
        Similar(entry, workout.Name, workout.Minutes);

    internal ActivityCheckIn[] PossibleMatches(ConnectedWorkout workout) =>
        Entries.Where(e => e.Key == null && Similar(e.Activity, workout)).Select(e => e.Activity)
            .OrderBy(a => Math.Abs(a.Minutes - workout.Minutes)).ThenBy(a => a.Id).ToArray();
}

// Weeks use the same seven-day window as Progress. Months follow the calendar.
internal readonly record struct WorkoutPeriod(DateOnly Anchor, bool Monthly)
{
    internal DateOnly Start => Monthly ? new(Anchor.Year, Anchor.Month, 1) : DiaryWeek.FirstDay(DiaryWeek.ClampEnd(Anchor));
    internal DateOnly End => Monthly ? new(Anchor.Year, Anchor.Month, DateTime.DaysInMonth(Anchor.Year, Anchor.Month)) : DiaryWeek.ClampEnd(Anchor);
    internal string Label => Monthly ? Anchor.ToString("MMMM yyyy", CultureInfo.CurrentCulture) : DiaryWeek.FormatRange(End);

    internal WorkoutPeriod Shift(int direction)
    {
        if (!Monthly) return new(DiaryWeek.Shift(End, direction), false);
        if ((Start == DateOnly.MinValue && direction < 0) || (End == DateOnly.MaxValue && direction > 0)) return this;
        return new(Anchor.AddMonths(direction), true);
    }
}
