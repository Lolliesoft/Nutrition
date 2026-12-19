using CalorieContext.Mobile;

internal static class MobileHealthReviewChecks
{
    internal static void Run(DateOnly today)
    {
        void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Android health review · " + message);
        }

        DateOnly D(int ago) => today.AddDays(-ago);
        DiaryEntry Food(int ago, string name, double? calories = 300) =>
            new(ago, D(ago), "Breakfast", name, 100, null, new Nutrition(calories, 10, 20, 5));
        DiaryEntry[] foods = [Food(1, "Pears"), Food(1, "pears"), Food(2, "Pears"), Food(3, "Rice"), Food(4, "Rice"),
            Food(0, "Toast", null)];
        var goals = new ActivityGoalHistory(new(8000, 4, 300, 480), []);
        var week = DiaryWeek.Create(today, foods, default, water: [new(D(1), 1500), new(today, 2000)],
            plans: day => new(new(day == D(1) ? 600 : 250, 100, 70, null), day == D(1) ? 1700 : 2000));
        var steps = ConnectedOverview.Info(HealthMeasure.Steps);
        ConnectedDay Step(int ago, int count) => new(D(ago), new(steps, HealthReadState.Available, new(count, [])));
        var active = new ActivityWeek(today, [new(HealthMeasure.Steps, [Step(1, 8000), Step(0, 0)])], goals);
        var calendar = GoalRow.Create(week, active);
        Check(calendar[0].Cells[6].Mark == GoalMark.Missing && calendar[0].Cells[5].Mark == GoalMark.At &&
            calendar[0].Cells[4].Mark == GoalMark.Above && calendar[0].Compared == 4 &&
            calendar[3].Cells[6].Mark == GoalMark.NoGoal && calendar[4].Cells[6].Mark == GoalMark.At &&
            calendar[4].Cells[5].Mark == GoalMark.Below, "daily nutrition and water targets, incomplete days");
        Check(calendar[^1].Cells[6].Mark == GoalMark.Below && calendar[^1].Compared == 2 &&
            calendar[^1].Reached == 1 && GoalRow.Create(week, null).Length == 5, "zero steps differs from a missing day");

        var history = new BiometricHistory(D(13), today, Measurement.Defaults,
        [
            new(1, BioMetric.Sleep, D(0), 420, 8, "h"),
            new(2, BioMetric.Sleep, D(1), 420, 8, "h"),
            new(3, BioMetric.Sleep, D(2), 420, 6, "h"),
            new(4, BioMetric.Sleep, D(3), 420, 6, "h"),
            new(5, BioMetric.Sleep, D(5), 420, 2, "h"),
            new(6, BioMetric.Pressure, D(1), 60, 130, "mmHg", 82),
            new(7, BioMetric.Pressure, D(1), 70, 120, "mmHg", 80),
            new(8, BioMetric.Pressure, D(7), 60, 110, "mmHg", 70),
            new(9, BioMetric.Glucose, D(3), 60, 100, "mg/dL", Context: "Fasting"),
            new(10, BioMetric.Glucose, D(3), 61, 102, "mg/dL", Context: "After meal"),
            new(11, BioMetric.Glucose, D(1), 62, 5, "mmol/L", Context: "Fasting")
        ]);
        var window = new InsightWindow(history, foods, [], goals, WeightUnit.Pounds);
        var remote = new Dictionary<(DateOnly, InsightMetric), InsightValue> { [(D(1), InsightMetric.Sleep)] = new(1, "watch") };
        var patterns = window.Patterns(remote).ToArray();
        var food = patterns.Single(p => p.Measure == InsightMetric.Sleep && p.CompareWith == null);
        Check(food.Detail.Contains("8 h 00 min (2 days)") && food.Detail.Contains("6 h 00 min (2 days)") &&
            patterns.Any(p => p.Measure == InsightMetric.Sleep && p.CompareWith == InsightMetric.Calories),
            "sleep aligned to the previous food date, repeat portions and saved priority");
        Check(!(window with { Foods = [Food(1, "Pears"), Food(1, "Pears"), Food(2, "Rice")] })
            .Patterns(remote).Any(), "insufficient matched days");

        var review = HealthComparisonRow.Create(today, history, [new(D(0), 15), new(D(6), 45)]);
        var pressure = review.Single(r => r.Name == "Blood pressure");
        Check(pressure.Previous == "110/70 mmHg" && pressure.Current == "120/80 mmHg" && pressure.Coverage == "1 → 1" &&
            review.Count(r => r.Name.StartsWith("Blood glucose")) == 3 && review.Last().Current == "30 min" &&
            review.Last().Previous == "—", "paired pressure, separate glucose groups, workout minutes");
        var previous = new ActivityWeek(D(7), [new(HealthMeasure.Steps, [Step(7, 7500)])], goals);
        Check(active.Compare(previous).Single().Previous.Contains("1 / 7 days") &&
            active.Compare(null).Single().Previous == "—", "weekly activity coverage");
        Console.WriteLine("v0.7.162–164 goal calendar, food pattern discovery and weekly health comparisons passed.");
    }
}
