using System.Globalization;

namespace CalorieContext.Mobile;

// Goal inputs use the units displayed in Profile. Convert once for comparisons against provider values.
internal sealed record ActivityGoals(int? Steps = null, double? Kilometres = null, int? ActiveKcal = null,
    int? SleepMinutes = null, ActivityAllowance? Allowance = null, WeeklyWorkoutGoals? Weekly = null)
{
    internal ActivityGoals Daily => Weekly == null && Allowance == null ? this : this with { Weekly = null, Allowance = null };

    internal bool IsValid => Steps is null or (> 0 and <= 1_000_000) &&
        Kilometres is null or (>= 0.01 and <= 1000) && ActiveKcal is null or (> 0 and <= 100_000) &&
        SleepMinutes is null or (> 0 and <= 1440) && Allowance is not { IsValid: false } && Weekly is not { IsValid: false } and not { Minutes: null, Sessions: null, RunningKm: null };

    internal double? Goal(HealthMeasure metric) => metric switch
    {
        HealthMeasure.Steps => Steps,
        HealthMeasure.Distance => Kilometres * 1000,
        HealthMeasure.ActiveEnergy => ActiveKcal * 1000d,
        HealthMeasure.Sleep => SleepMinutes * 60000d,
        _ => null
    };

    internal static string Format(HealthMeasure metric, double value) => metric switch
    {
        HealthMeasure.Sleep => HealthValue.Duration(TimeSpan.FromMilliseconds(value)),
        HealthMeasure.Distance => $"{value / 1000:0.##} km",
        HealthMeasure.ActiveEnergy => $"{value / 1000:N0} kcal",
        HealthMeasure.HeartRate or HealthMeasure.RestingHeartRate => $"{value:N0} bpm",
        _ => $"{value:N0}"
    };

    internal static bool TryRead(string? steps, string? km, string? energy, string? hours, string? minutes,
        bool adjust, string? included, string? cap, out ActivityGoals goals, out string error)
    {
        goals = new();
        error = "";
        static int? Whole(string? input) => string.IsNullOrWhiteSpace(input) ? null :
            int.TryParse(input.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int i) ? i : -1;
        var distance = string.IsNullOrWhiteSpace(km) ? (double?)null :
            double.TryParse(km.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var d) ||
            double.TryParse(km.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) ? d : -1;
        var s = Whole(steps);
        var a = Whole(energy);
        var h = Whole(hours);
        var m = Whole(minutes);
        int? duration = h == null && m == null ? null : h is < 0 or > 24 || m is < 0 or > 59 ? -1 :
            60 * (h ?? 0) + (m ?? 0);
        var rule = adjust ? new ActivityAllowance(Whole(included) ?? -1, Whole(cap) ?? -1) : null;
        goals = new(s, distance, a, duration, rule);
        if (s is < 1 or > 1_000_000) error = "Enter a whole step goal from 1 to 1,000,000.";
        else if (distance.HasValue && distance is not (>= 0.01 and <= 1000)) error = "Enter a distance from 0.01 to 1,000 km.";
        else if (a is < 1 or > 100_000) error = "Enter a whole active calorie goal from 1 to 100,000.";
        else if (duration is < 1 or > 1440) error = "Enter up to 24 hours of sleep, with 0 to 59 minutes.";
        else if (rule is { IsValid: false }) error = "Enter whole kcal for activity already included (0–100,000) and the maximum extra (1–100,000).";
        return error.Length == 0 && goals.IsValid;
    }
}

// Older rules have no source flag. Keep them on Health Connect, even if a watch is disconnected.
internal sealed record ActivityAllowance(int IncludedKcal, int MaxExtraKcal)
{
    public bool UseSavedWorkouts { get; init; }
    internal string SourceName => UseSavedWorkouts ? "Saved workouts" : "Health Connect";
    internal bool IsValid => IncludedKcal is >= 0 and <= 100_000 && MaxExtraKcal is > 0 and <= 100_000;

    internal int? Extra(HealthRead? active, DateOnly date, DateOnly today)
        => date == today ? Estimate(active) : null;

    // Historical estimates are for display only. Keep the dashboard's today-only guard.
    internal int? Estimate(HealthRead? active, SavedActivityDay? saved = null) =>
        Calculate(UseSavedWorkouts ? saved?.CompleteKcal : ConnectedKcal(active));

    internal static double? ConnectedKcal(HealthRead? active) =>
        active is { State: HealthReadState.Available, Info.Metric: HealthMeasure.ActiveEnergy, Value.Number: var amount }
            && double.IsFinite(amount) && amount >= 0 ? amount / 1000 : null;

    internal int? Calculate(double? kcal) => IsValid && kcal is >= 0 and < double.PositiveInfinity
        ? (int)Math.Clamp(Math.Floor(kcal.Value) - IncludedKcal, 0, MaxExtraKcal) : null;

    internal static DiaryDaySummary Apply(DiaryDaySummary day, int? extra) =>
        day.Calories.HasTarget && extra is > 0
            ? day with { Calories = day.Calories with { Target = day.Calories.Target + extra } }
            : day;
}

internal sealed record ActivityReportRow(string Name, string Value, string Coverage, string Goal)
{
    public string Previous { get; init; } = "";
}

internal sealed record ActivityWeek(DateOnly End, IReadOnlyList<ConnectedSeries> Series, ActivityGoalHistory Goals)
{
    internal static Task<ActivityWeek> LoadAsync(DateOnly end, DateOnly today, ActivityGoalHistory goals,
        HealthMeasureInfo[] types, Func<DateOnly, HealthMeasureInfo[], CancellationToken, Task<HealthRead[]>> read,
        CancellationToken token) =>
        LoadRangeAsync(DiaryWeek.FirstDay(end), DiaryWeek.ClampEnd(end), today, goals, types, read, token);

    internal static async Task<ActivityWeek> LoadRangeAsync(DateOnly first, DateOnly end, DateOnly today, ActivityGoalHistory goals,
        HealthMeasureInfo[] types, Func<DateOnly, HealthMeasureInfo[], CancellationToken, Task<HealthRead[]>> read,
        CancellationToken token)
    {
        var dates = Enumerable.Range(0, end.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToArray();
        var rows = new Dictionary<DateOnly, HealthRead[]>();
        foreach (var date in dates)
        {
            token.ThrowIfCancellationRequested();
            if (HealthConnectSummary.InRange(date, today)) rows[date] = await read(date, types, token);
        }
        token.ThrowIfCancellationRequested();
        return new(end, types.Select(t => new ConnectedSeries(t.Metric, dates.Select(date =>
            new ConnectedDay(date, rows.GetValueOrDefault(date)?.FirstOrDefault(x => x.Info == t))).ToArray())).ToArray(), goals);
    }

    internal ActivityReportRow[] Compare(ActivityWeek? previous)
    {
        var before = previous?.Report().Select((row, i) => (previous.Series[i].Metric, row))
            .ToDictionary(pair => pair.Metric, pair => pair.row);
        return Report().Select((row, i) =>
        {
            var prior = before?.GetValueOrDefault(Series[i].Metric);
            return row with { Previous = prior == null ? "—" : $"{prior.Value} · {prior.Coverage}" +
                (prior.Goal.Length > 0 ? $" · {prior.Goal}" : "") };
        }).ToArray();
    }

    internal ActivityReportRow[] Report() => Series.Select(series =>
    {
        var metric = series.Metric;
        string name = metric switch
        {
            HealthMeasure.Steps => "Average steps",
            HealthMeasure.Distance => "Total distance",
            HealthMeasure.Sleep => "Average sleep",
            HealthMeasure.ActiveEnergy => "Total active calories",
            HealthMeasure.RestingHeartRate => "Average resting heart rate",
            _ => "Average heart rate"
        };
        double? value = series.Average;
        if (value.HasValue && metric is HealthMeasure.ActiveEnergy or HealthMeasure.Distance)
            value = series.Days.Sum(d => d.Reading?.Value?.Number);
        return new ActivityReportRow(name, value.HasValue ? ActivityGoals.Format(metric, value.Value) : "—",
            $"{series.Count} / 7 days", series.GoalSummary(Goals));
    }).ToArray();
}
