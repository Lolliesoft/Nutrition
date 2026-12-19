namespace CalorieContext.Mobile;

// Time series use local calendar dates. Keep provider values in this view only.
internal enum InsightMetric
{
    Weight, Sleep, Steps, ActiveCalories, WorkoutMinutes, RestingPulse, HeartRate,
    BodyFat, EnergyRating, Mood,
    Calories, Protein, Carbs, Fat, Fibre, Sodium
}

internal sealed record InsightValue(double Number, string Source);
internal sealed record InsightPair(DateOnly Day, InsightValue First, InsightValue Second);
internal sealed record InsightSummary(InsightMetric First, InsightMetric Second, string WeightUnit,
    InsightPair[] Pairs, ActivityGoalHistory Goals)
{
    internal static string Name(InsightMetric metric) => metric switch
    {
        InsightMetric.BodyFat => "Body fat",
        InsightMetric.EnergyRating => "Energy rating",
        InsightMetric.ActiveCalories => "Active calories",
        InsightMetric.RestingPulse => "Resting heart rate",
        InsightMetric.HeartRate => "Avg. heart rate",
        InsightMetric.WorkoutMinutes => "Workout minutes",
        _ => metric.ToString()
    };

    internal string Format(InsightMetric metric, double value) => metric switch
    {
        InsightMetric.Sleep => HealthValue.Duration(TimeSpan.FromHours(value)),
        InsightMetric.Weight => $"{value:0.##} {WeightUnit}",
        InsightMetric.BodyFat => $"{value:0.##}%",
        InsightMetric.EnergyRating or InsightMetric.Mood => $"{value:0.##} / 5",
        InsightMetric.WorkoutMinutes => $"{value:0.#} min",
        InsightMetric.Steps => $"{value:N0} steps",
        InsightMetric.HeartRate or InsightMetric.RestingPulse => $"{value:0.#} bpm",
        InsightMetric.Calories or InsightMetric.ActiveCalories => $"{value:N0} kcal",
        InsightMetric.Sodium => $"{value:0.#} mg",
        _ => $"{value:0.##} g"
    };

    internal bool PriorFood => First == InsightMetric.Sleep && Second >= InsightMetric.Calories;

    internal string Observation() => GroupComparison(out _);

    internal string GroupComparison(out bool comparable)
    {
        comparable = false;
        const string few = "A comparison needs at least two matching days in each group.";
        if (Pairs.Length < 4) return few;
        double? Goal(InsightPair pair)
        {
            var goals = Goals.On(pair.Day);
            return First switch
            {
                InsightMetric.Sleep => goals.SleepMinutes / 60.0,
                InsightMetric.Steps => goals.Steps,
                InsightMetric.ActiveCalories => goals.ActiveKcal,
                _ => null
            };
        }
        var dated = Pairs.Select(p => (Pair: p, Target: Goal(p))).ToArray();
        var targets = dated.Select(p => p.Target).Distinct().ToArray();
        InsightPair[] lower, higher;
        string level;
        if (targets.Any(n => n.HasValue))
        {
            // Never count an unconfigured date as missing a goal, or mix goals with medians.
            lower = dated.Where(p => p.Pair.First.Number < p.Target).Select(p => p.Pair).ToArray();
            higher = dated.Where(p => p.Pair.First.Number >= p.Target).Select(p => p.Pair).ToArray();
            level = targets.Length == 1 ? $"{Name(First)} goal · {Format(First, targets[0]!.Value)}"
                : $"{Name(First)} goals by date · Only days with a goal";
        }
        else
        {
            var sorted = Pairs.Select(p => p.First.Number).Order().ToArray();
            double split = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
            lower = Pairs.Where(p => p.First.Number < split).ToArray();
            higher = Pairs.Where(p => p.First.Number >= split).ToArray();
            level = $"{Name(First)} median · {Format(First, split)}";
        }
        if (lower.Length < 2 || higher.Length < 2) return $"{level}\n{few}";
        comparable = true;
        string Mean(InsightPair[] days) => $"{Format(Second, days.Average(p => p.Second.Number))} ({days.Length} days)";
        return $"{level}\nAverage {(PriorFood ? "previous day’s " : "")}{Name(Second).ToLowerInvariant()}\n" +
            $"At or above · {Mean(higher)}\nBelow · {Mean(lower)}";
    }
}

internal sealed record InsightPattern(string Title, string Detail, InsightMetric Measure, InsightMetric? CompareWith);

internal sealed record InsightWindow(BiometricHistory History, IReadOnlyList<DiaryEntry> Foods,
    IReadOnlyList<ActivityDayTotal> Activity, ActivityGoalHistory Goals, WeightUnit Unit)
{
    internal static HealthMeasureInfo? ProviderType(InsightMetric metric)
    {
        HealthMeasure? type = metric switch
        {
            InsightMetric.Sleep => HealthMeasure.Sleep,
            InsightMetric.Steps => HealthMeasure.Steps,
            InsightMetric.ActiveCalories => HealthMeasure.ActiveEnergy,
            InsightMetric.RestingPulse => HealthMeasure.RestingHeartRate,
            InsightMetric.HeartRate => HealthMeasure.HeartRate,
            InsightMetric.Weight => HealthMeasure.Weight,
            InsightMetric.BodyFat => HealthMeasure.BodyFat,
            _ => null
        };
        return HealthMeasureInfo.All.FirstOrDefault(i => i.Metric == type);
    }

    internal static readonly (InsightMetric Measure, InsightMetric CompareWith)[] Questions =
    [
        (InsightMetric.Sleep, InsightMetric.Calories),
        (InsightMetric.Steps, InsightMetric.Sleep),
        (InsightMetric.WorkoutMinutes, InsightMetric.Protein),
        (InsightMetric.Weight, InsightMetric.Calories),
        (InsightMetric.Sleep, InsightMetric.RestingPulse),
        (InsightMetric.ActiveCalories, InsightMetric.Fibre),
        (InsightMetric.Sleep, InsightMetric.EnergyRating),
        (InsightMetric.Steps, InsightMetric.Mood),
        (InsightMetric.RestingPulse, InsightMetric.WorkoutMinutes),
        (InsightMetric.BodyFat, InsightMetric.Steps)
    ];

    internal IEnumerable<InsightPattern> Patterns(IReadOnlyDictionary<(DateOnly, InsightMetric), InsightValue> connected)
    {
        // Count days, never portions. Days without any food records cannot be a comparison group.
        var foodsByDay = Foods.ToLookup(f => f.Day, f => f.Name.Trim());
        foreach (var metric in new[] { InsightMetric.Sleep, InsightMetric.WorkoutMinutes, InsightMetric.Weight })
        {
            bool prior = metric == InsightMetric.Sleep;
            var readings = Compare(metric, metric, connected);
            var matched = readings.Pairs.Where(p => !prior || p.Day.DayNumber > 0)
                .Select(p => (p.First.Number, Names: foodsByDay[prior ? p.Day.AddDays(-1) : p.Day]
                    .Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)))
                .Where(p => p.Names.Count > 0).ToArray();
            var food = matched.SelectMany(p => p.Names).GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() >= 2 && matched.Length - g.Count() >= 2)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault()?.Key;
            if (food == null) continue;
            string Mean(bool included)
            {
                var subset = matched.Where(p => p.Names.Contains(food) == included).ToArray();
                return $"{readings.Format(metric, subset.Average(p => p.Number))} ({subset.Length} days)";
            }
            yield return new(food, $"Average {InsightSummary.Name(metric).ToLowerInvariant()}" +
                (prior ? " the following night, by wake date" : " on the same day") +
                $"\nFood logged · {Mean(true)}\nOther logged days · {Mean(false)}", metric, null);
        }
        foreach (var (first, second) in Questions)
        {
            var match = Compare(first, second, connected);
            string message = match.GroupComparison(out bool comparable);
            if (comparable) yield return new($"{InsightSummary.Name(first)} & {InsightSummary.Name(second)}",
                message, first, second);
        }
    }

    internal InsightSummary Compare(InsightMetric first, InsightMetric second,
        IReadOnlyDictionary<(DateOnly, InsightMetric), InsightValue> connected)
    {
        var meals = Foods.ToLookup(f => f.Day);
        var values = new Dictionary<(DateOnly, InsightMetric), InsightValue>();
        foreach (var item in Activity)
            values[(item.Day, InsightMetric.WorkoutMinutes)] = new(item.Minutes, "Activity check-ins");
        // Keep the latest eligible local reading. An active pulse is never a resting pulse.
        foreach (var reading in History.Readings.OrderBy(r => r.Minute).ThenBy(r => r.Id))
        {
            InsightMetric? field = reading.Metric switch
            {
                BioMetric.Weight => InsightMetric.Weight,
                BioMetric.Sleep => InsightMetric.Sleep,
                BioMetric.BodyFat => InsightMetric.BodyFat,
                BioMetric.Energy => InsightMetric.EnergyRating,
                BioMetric.Mood => InsightMetric.Mood,
                BioMetric.HeartRate when reading.Context == "Resting" => InsightMetric.RestingPulse,
                _ => null
            };
            if (field is { } metric) values[(reading.Day, metric)] = new(reading.Value,
                metric == InsightMetric.Weight ? "Weight check-in" : "Biometrics");
        }
        InsightValue? Read(DateOnly date, InsightMetric metric)
        {
            if (metric < InsightMetric.Calories)
                return values.GetValueOrDefault((date, metric)) ?? connected.GetValueOrDefault((date, metric));
            var field = metric switch
            {
                InsightMetric.Calories => SwapGoal.Calories,
                InsightMetric.Sodium => DiaryNutrient.Optional.Single(n => n.Id == 1),
                InsightMetric.Fibre => DiaryNutrient.Optional.Single(n => n.Id == 6),
                _ => DiaryNutrient.Macros.Single(n => n.Name == metric.ToString())
            };
            var day = LoggedNutrient.ForDay(meals[date], field.Read);
            return day is { EntryCount: > 0, IsComplete: true, Subtotal: double amount }
                ? new(amount, $"Diary · {date:MMM d}") : null;
        }
        var pairs = new List<InsightPair>();
        for (int d = History.First.DayNumber; d <= History.Last.DayNumber; d++)
        {
            var date = DateOnly.FromDayNumber(d);
            bool prior = first == InsightMetric.Sleep && second >= InsightMetric.Calories;
            if (prior && d == 0) continue;
            if (Read(date, first) is { } x && Read(prior ? date.AddDays(-1) : date, second) is { } y)
                pairs.Add(new(date, x, y));
        }
        return new(first, second, WeightCheckIn.Symbol(Unit), pairs.ToArray(), Goals);
    }
}

internal sealed partial class DiaryStore
{
    internal InsightWindow ReadInsightWindow(DateOnly end, int count)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var history = ReadBiometrics(db, tx, end, count);
        var foods = ReadDiaryRange(db, tx, BiometricHistory.Start(end, count + 1), end);
        var activity = ReadWeekCheckIns(db, tx, history.First, end).ActivityDays;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        return new(history, foods, activity, ReadActivityHistory(command, history.First, end),
            ReadPreferredWeightUnit(db, tx));
    }
}
