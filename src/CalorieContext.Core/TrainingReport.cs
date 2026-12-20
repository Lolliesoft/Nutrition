namespace CalorieContext.Core;

// Sessions are confirmed diary rows. A daily active-energy reading is never a session.
public sealed record TrainingSession(string Name, double Minutes, double? Calories, string Source,
    string? Kind = null, double? AverageBpm = null)
{
    public string Activity => string.IsNullOrWhiteSpace(Kind) ? Name.Trim() : Kind.Trim();
    public bool Matches(string? activity) => activity == null ||
        string.Equals(activity, Activity, StringComparison.OrdinalIgnoreCase);
    public string Description => $"{Name} · {Minutes:0.#} min · {Source}" +
        (Calories.HasValue ? $" · {Calories:N0} kcal" : "") +
        (AverageBpm.HasValue ? $" · {AverageBpm:N0} bpm" : "");
}

public sealed record TrainingDay(DateOnly Date, ScheduledMacros? Logged, long? WaterMl, TrainingSession[] Sessions)
{
    public bool Workout => Sessions.Length > 0;
    public bool HasData => Workout || Logged != null || WaterMl.HasValue;
    public string Details => $"{Date:ddd, MMM d} · " +
        (Workout ? $"{Sessions.Length} session{(Sessions.Length == 1 ? "" : "s")} · {Sessions.Sum(s => s.Minutes):0.#} min" : "Rest");
    public string Food => $"{TrainingStat.Number(Logged?.Calories)} kcal · " +
        $"P {TrainingStat.Number(Logged?.Protein, "0.#")} g · C {TrainingStat.Number(Logged?.Carbs, "0.#")} g · F {TrainingStat.Number(Logged?.Fat, "0.#")} g";
}

public readonly record struct TrainingStat(double? Value, int Count)
{
    public static TrainingStat Average(IEnumerable<double?> sequence)
    {
        var values = sequence.OfType<double>().Where(double.IsFinite).ToArray();
        return values.Length == 0 ? default : new(values.Average(), values.Length);
    }

    public static string Number(double? value, string format = "N0") => value?.ToString(format) ?? "—";
    public string Text(string format) => Value == null ? "—" : $"{Number(Value, format)}  ({Count})";
}

public sealed record TrainingPair(string Label, TrainingStat Workout, TrainingStat Rest, string Format)
{
    public string ActiveText => Workout.Text(Format);
    public string RestText => Rest.Text(Format);
    public string Difference => TrainingStat.Number(Workout.Value - Rest.Value, "+0.#;-0.#;0");
}

public sealed record TrainingPeriod(TrainingDay[] Days, string? Activity)
{
    public DateOnly First => Days[0].Date;
    public DateOnly Last => Days[^1].Date;
    public string Range => Days.Length == 1 ? $"{Last:MMM d, yyyy}" : $"{First:MMM d} – {Last:MMM d, yyyy}";
    public TrainingDay[] WorkoutDays { get; } = Days.Where(d => d.Sessions.Any(s => s.Matches(Activity))).ToArray();
    public TrainingDay[] RestDays { get; } = Days.Where(d => !d.Workout).ToArray();
    public TrainingSession[] Sessions { get; } = Days.SelectMany(d => d.Sessions).Where(s => s.Matches(Activity)).ToArray();
    public int MixedDays => WorkoutDays.Count(d => d.Sessions.Any(s => !s.Matches(Activity)));
    public int OmittedDays => Days.Length - WorkoutDays.Length - RestDays.Length;
    public IEnumerable<TrainingDay> Included => Days.Where(d => !d.Workout || d.Sessions.Any(s => s.Matches(Activity)));
    public double Minutes => Sessions.Sum(s => s.Minutes);
    public string SessionText => $"{Sessions.Length} sessions · {Minutes:N0} min · {WorkoutDays.Length} workout days";
    public string Coverage => $"{WorkoutDays.Length} workout · {RestDays.Length} rest" +
        (Activity == null ? "" : $" · {OmittedDays} other days excluded · {MixedDays} mixed days included");
    public TrainingStat HeartRate => TrainingStat.Average(Sessions.Select(s => s.AverageBpm));
    public TrainingStat Energy
    {
        get
        {
            var known = Sessions.Where(s => s.Calories.HasValue).ToArray();
            return known.Length == 0 ? default : new(known.Sum(s => s.Calories!.Value), known.Length);
        }
    }
    public TrainingStat Rate
    {
        get
        {
            var known = Sessions.Where(s => s.Calories.HasValue && s.Minutes > 0).ToArray();
            return known.Length == 0 ? default :
                new(known.Sum(s => s.Calories!.Value) / known.Sum(s => s.Minutes), known.Length);
        }
    }
    public TrainingPair Compare(string name, Func<TrainingDay, double?> value, string format = "N0") =>
        new(name, TrainingStat.Average(WorkoutDays.Select(value)), TrainingStat.Average(RestDays.Select(value)), format);

    public TrainingPair[] Nutrition(string waterUnit = "mL", double mlPerUnit = 1) =>
    [
        Compare("Energy · kcal", d => d.Logged?.Calories),
        Compare("Protein · g", d => d.Logged?.Protein, "0.#"),
        Compare("Carbs · g", d => d.Logged?.Carbs, "0.#"),
        Compare("Fat · g", d => d.Logged?.Fat, "0.#"),
        Compare("Water · " + waterUnit, d => d.WaterMl / mlPerUnit, mlPerUnit == 1 ? "N0" : "0.#")
    ];

    public string Recap
    {
        get
        {
            var days = Included.ToArray();
            var calories = TrainingStat.Average(days.Select(d => d.Logged?.Calories));
            var protein = TrainingStat.Average(days.Select(d => d.Logged?.Protein));
            return $"{SessionText}\nDaily averages · {calories.Text("N0")} kcal · {protein.Text("0.#")} g protein";
        }
    }
}

// A single bounded read powers the selected period, its comparison and the weekly cards.
public sealed class TrainingReport
{
    public TrainingDay[] Days { get; }
    public int Length { get; }
    public string[] Activities { get; }
    public static DateOnly Earliest(DateOnly end, int length)
    {
        if (length is not (7 or 30)) throw new ArgumentOutOfRangeException(nameof(length));
        return DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - 2 * length + 1));
    }

    public TrainingReport(TrainingDay[] days, int length)
    {
        if (days.Length == 0 || days[0].Date != Earliest(days[^1].Date, length) ||
            days.Where((d, i) => d.Date.DayNumber != days[0].Date.DayNumber + i).Any())
            throw new ArgumentException("A consecutive training window is required.", nameof(days));
        Days = days;
        Length = length;
        Activities = days.SelectMany(d => d.Sessions).Select(s => s.Activity)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public TrainingPeriod Current(string? activity = null) => new(Days.TakeLast(Length).ToArray(), activity);
    public TrainingPeriod? Previous(string? activity = null) =>
        Days.Length <= Length ? null : new(Days[..^Length], activity);

    public IEnumerable<TrainingPeriod> Weeks(string? activity = null) =>
        Current(activity).Days.Reverse().Chunk(7).Select(chunk => new TrainingPeriod(chunk.Reverse().ToArray(), activity));
}
