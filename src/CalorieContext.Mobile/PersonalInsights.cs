namespace CalorieContext.Mobile;

// Time series use local calendar dates. Keep provider values in this view only.
internal enum InsightMetric
{
    Weight, Sleep, Steps, ActiveCalories, WorkoutMinutes, RestingPulse, HeartRate,
    Calories, Protein, Carbs, Fat, Fibre, Sodium
}

internal sealed record InsightValue(double Number, string Source);
internal sealed record InsightPair(DateOnly Day, InsightValue First, InsightValue Second);
internal sealed record InsightSummary(InsightMetric First, InsightMetric Second, string WeightUnit,
    InsightPair[] Pairs, ActivityGoals Goals)
{
    internal static string Name(InsightMetric metric) => metric switch
    {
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
        InsightMetric.WorkoutMinutes => $"{value:0.#} min",
        InsightMetric.Steps => $"{value:N0} steps",
        InsightMetric.HeartRate or InsightMetric.RestingPulse => $"{value:0.#} bpm",
        InsightMetric.Calories or InsightMetric.ActiveCalories => $"{value:N0} kcal",
        InsightMetric.Sodium => $"{value:0.#} mg",
        _ => $"{value:0.##} g"
    };

    internal bool PriorFood => First == InsightMetric.Sleep && Second >= InsightMetric.Calories;

    internal string Observation()
    {
        const string few = "A comparison needs at least two matching days in each group.";
        if (Pairs.Length < 4) return few;
        var sorted = Pairs.Select(p => p.First.Number).Order().ToArray();
        double? goal = First switch
        {
            InsightMetric.Sleep => Goals.SleepMinutes / 60.0,
            InsightMetric.Steps => Goals.Steps,
            InsightMetric.ActiveCalories => Goals.ActiveKcal,
            _ => null
        };
        double split = goal ?? (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
        var lower = Pairs.Where(p => p.First.Number < split).ToArray();
        var higher = Pairs.Where(p => p.First.Number >= split).ToArray();
        string level = $"{Name(First)} {(goal.HasValue ? "goal" : "median")} · {Format(First, split)}";
        if (lower.Length < 2 || higher.Length < 2) return $"{level}\n{few}";
        string Mean(InsightPair[] days) => $"{Format(Second, days.Average(p => p.Second.Number))} ({days.Length} days)";
        return $"{level}\nAverage {(PriorFood ? "previous day’s " : "")}{Name(Second).ToLowerInvariant()}\n" +
            $"At or above · {Mean(higher)}\nBelow · {Mean(lower)}";
    }
}

internal sealed record InsightWindow(BiometricHistory History, IReadOnlyList<DiaryEntry> Foods,
    IReadOnlyList<ActivityDayTotal> Activity, ActivityGoals Goals, WeightUnit Unit)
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
            _ => null
        };
        return HealthMeasureInfo.All.FirstOrDefault(i => i.Metric == type);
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
        return new(history, foods, activity, ReadActivityGoals(command), ReadPreferredWeightUnit(db, tx));
    }
}
