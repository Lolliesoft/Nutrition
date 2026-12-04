using System.Globalization;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal enum ReportView { Overview, Breakdown, DailySummary, Nutrients, Exercise, Steps, Weight, Water }
internal enum PlotStyle { Line, Dashed, Dotted, Bar, TableOnly, Points }
internal enum PlotMarker { Circle, Diamond, Square, Hollow }

internal sealed record ReportNutrient(string Label, string Unit, Func<Nutrients, double?> Value, string? Target = null);
internal sealed record ReportCard(string Label, string Value, string Detail = "");
internal sealed record ReportTable(string[] Headers, object?[][] Rows);
internal sealed record MacroReport(string Title, ReportRange Range, MacroBreakdown Breakdown);

internal sealed record PlotSeries(string Label, string BrushKey, PlotStyle Style,
    IReadOnlyDictionary<int, double> Points, double? Level = null, bool IsPrevious = false)
{
    internal PlotMarker Marker { get; init; }
    public double? ValueAt(int offset) => Level ?? (Points.TryGetValue(offset, out var value) ? value : null);
}

internal sealed record ReportTrend(ReportRange Range, ReportRange? Previous, string Unit, PlotSeries[] Series,
    bool ConnectAcrossGaps = false, bool TightAxis = false)
{
    internal IReadOnlyList<int> EventOffsets { get; init; } = [];

    public int[] RowOffsets() => Range.Days <= 366
        ? Enumerable.Range(0, Range.Days).ToArray()
        : Series.SelectMany(series => series.Points.Keys).Distinct().Order().ToArray();

    public ReportTable Table()
    {
        List<string> headers = ["Date"];
        headers.AddRange(Series.Where(s => !s.IsPrevious).Select(s => $"{s.Label} ({Unit})"));
        if (Previous.HasValue)
        {
            headers.Add("Previous date");
            headers.AddRange(Series.Where(s => s.IsPrevious).Select(s => $"{s.Label} ({Unit})"));
        }

        object?[] Row(int offset)
        {
            List<object?> values = [Range.DateAt(offset)];
            values.AddRange(Series.Where(s => !s.IsPrevious).Select(s => (object?)s.ValueAt(offset)));
            if (Previous is ReportRange previous)
            {
                values.Add(previous.DateAt(offset));
                values.AddRange(Series.Where(s => s.IsPrevious).Select(s => (object?)s.ValueAt(offset)));
            }
            return values.ToArray();
        }
        return new(headers.ToArray(), RowOffsets().Select(Row).ToArray());
    }
}

internal sealed record ReportViewData(string Title, string Dates, ReportCard[] Cards, string Note,
    ReportTrend? Trend = null, MacroReport[]? Macros = null, ReportTable? Summary = null)
{
    public ReportTable Table() => Summary ?? Trend?.Table() ?? new(
        ["Period", "Start date", "End date", "Days with complete macros", "Average carbohydrate Calories",
            "Average protein Calories", "Average fat Calories", "Carbohydrate %", "Protein %", "Fat %"],
        (Macros ?? []).Select(item =>
        {
            var b = item.Breakdown;
            double? Percent(double part) => b.Calories > 0 ? 100 * (part / b.Calories) : null;
            return new object?[] { item.Title, item.Range.Start, item.Range.End, b.RecordedDays,
                b.RecordedDays > 0 ? b.Carbs : null, b.RecordedDays > 0 ? b.Protein : null,
                b.RecordedDays > 0 ? b.Fat : null, Percent(b.Carbs), Percent(b.Protein), Percent(b.Fat) };
        }).ToArray());
}

internal sealed class ReportViews(DiaryReport diary, ReportRange range, ReportRange? previous)
{
    internal static readonly ReportNutrient[] Nutrients =
    [
        new("Calories", "Cal", n => n.Calories, "calorie_target"),
        new("Carbs", "g", n => n.Carbs, "carb_target"),
        new("Fat", "g", n => n.Fat, "fat_target"),
        new("Protein", "g", n => n.Protein, "protein_target"),
        new("Fiber", "g", n => n.Fiber, "fiber_target"),
        new("Saturated fat", "g", n => n.SatFat),
        new("Cholesterol", "mg", n => n.Cholesterol),
        new("Sodium", "mg", n => n.Sodium),
        new("Sugar", "g", n => n.Sugar),
        new("Calcium", "mg", n => n.Calcium)
    ];

    readonly ReportDay[] currentDays = diary.Within(range).OrderBy(day => day.Date).ToArray();
    readonly ReportDay[] previousDays = previous is ReportRange period
        ? diary.Within(period).OrderBy(day => day.Date).ToArray() : [];

    public ReportViewData Build(ReportView view, IReadOnlyList<string> mealOrder, ReportNutrient nutrient, bool exerciseCalories) => view switch
    {
        ReportView.Overview => Overview(),
        ReportView.Breakdown => Breakdown(),
        ReportView.DailySummary => DailySummary(mealOrder),
        ReportView.Nutrients => Metric(nutrient.Label, nutrient.Unit, day => day.Nutrition is { } n ? nutrient.Value(n) : null,
            nutrient.Target, "A nutrient total is available when every food logged that day has a value for it."),
        ReportView.Exercise => Exercise(exerciseCalories),
        ReportView.Steps => Metric("Steps", "steps", day => day.Steps, null, "Steps come from saved check-ins."),
        ReportView.Weight => Weight(),
        ReportView.Water => Metric("Water", "cups", day => day.Water, "water_target", "Water is shown in diary cups."),
        _ => throw new ArgumentOutOfRangeException(nameof(view))
    };

    ReportViewData Overview()
    {
        var intake = Points("Food Calories", "Accent", PlotStyle.Line, day => day.Nutrition?.Calories);
        var net = Points("Net logged", "InfoText", PlotStyle.Dashed, day => day.NetCalories);
        var active = Points("Active Calories", "PositiveText", PlotStyle.Line, day => day.ActiveCalories);
        var target = diary.Target("calorie_target");
        var trend = Trend("Cal", [intake, net], intake.Label, day => day.Nutrition?.Calories, target, "Current base target");
        return new("Nutrition overview", Dates(),
            [AverageCard("Avg. food Calories", intake, day => day.Nutrition?.Calories, "Cal"),
             new("Current base target", Format(target, "Cal"), target.HasValue ? "From Targets" : "Unset"),
             AverageCard("Avg. active exercise", active, day => day.ActiveCalories, "Cal"),
             AverageCard("Avg. net logged", net, day => day.NetCalories, "Cal")],
            "Net logged subtracts all logged exercise Calories from food Calories. Averages use days with a value for each measure.", trend);
    }

    ReportViewData Breakdown()
    {
        var first = previous.HasValue ? range : new(range.End, range.End);
        var second = previous ?? (range.Days == 1 ? ReportRange.EndingOn(range.End, 7) : range);
        string secondTitle = previous.HasValue ? "Previous period" : second.Days == 7 ? "Trailing 7 days" : "Selected period";
        return new("Macronutrient breakdown", Dates(), [],
            "Shares use 4 Calories per gram of carbohydrate or protein and 9 per gram of fat. Each chart uses days when all three totals are available.",
            Macros: [new(previous.HasValue ? "Selected period" : "Selected day", first, MacroBreakdown.Calculate(diary.Within(first))),
                     new(secondTitle, second, MacroBreakdown.Calculate(diary.Within(second)))]);
    }

    ReportViewData DailySummary(IReadOnlyList<string> mealOrder)
    {
        var day = diary.Day(range.End);
        var meals = day?.Meals ?? [];
        object?[] Row(string label, long entries, Nutrients? nutrition) =>
            new object?[] { label, entries }.Concat(Nutrients.Select(n => (object?)(nutrition is null ? null : n.Value(nutrition)))).ToArray();

        var mealRows = mealOrder.Concat(meals.Select(meal => meal.Name).Where(name => !mealOrder.Contains(name)).Order())
            .Join(meals, name => name, meal => meal.Name, (name, meal) => Row(name, meal.Entries, meal.Nutrition));
        long count = meals.Sum(meal => meal.Entries);
        var summary = new ReportTable(["Meal", "Foods", .. Nutrients.Select(n => $"{n.Label} ({n.Unit})")],
            [Row("Daily total", count, day?.Nutrition), .. mealRows]);
        return new("Daily summary", range.End.ToString("D"),
            [new("Food Calories", Format(day?.Nutrition?.Calories, "Cal")), new("Foods logged", count.ToString("N0")),
             new("Exercise", Format(day?.ExerciseMinutes, "min")), new("Water", Format(day?.Water, "cups"))],
            "Use the ending date to review a different day. A dash marks an unavailable total.", Summary: summary);
    }

    ReportViewData Metric(string label, string unit, Func<ReportDay, double?> value, string? targetKey, string note)
    {
        var points = Points(label, "Accent", PlotStyle.Bar, value);
        var target = diary.Target(targetKey);
        return new(label, Dates(),
            [AverageCard("Daily average", points, value, unit), new("Days recorded", $"{points.Points.Count:N0} / {range.Days:N0}")],
            note + " The chart leaves gaps for days without a value.", Trend(unit, [points], label, value, target));
    }

    ReportViewData Exercise(bool calories)
    {
        var minutes = Points("Duration", "Accent", PlotStyle.Bar, day => day.ExerciseMinutes);
        var active = Points("Active Calories", "Accent", PlotStyle.Bar, day => day.ActiveCalories);
        var other = Points("Total / unknown basis", "InfoText", PlotStyle.Bar, day => day.OtherExerciseCalories);
        var logged = Points("Logged Calories", "Ink", PlotStyle.TableOnly, day => day.ExerciseCalories);
        var trend = calories
            ? Trend("Cal", [active, other, logged], logged.Label, day => day.ExerciseCalories)
            : Trend("min", [minutes], minutes.Label, day => day.ExerciseMinutes, diary.Target("exercise_target"));
        return new(calories ? "Exercise Calories" : "Exercise duration", Dates(),
            [TotalCard("Total duration", minutes, day => day.ExerciseMinutes, "min"),
             TotalCard("Logged Calories", logged, day => day.ExerciseCalories, "Cal"),
             TotalCard("Active Calories", active, day => day.ActiveCalories, "Cal")],
            "Active Calories come from entries with an active energy basis. Days without an exercise entry appear as gaps.", trend);
    }

    ReportViewData Weight()
    {
        var measured = Points("Weight", "Accent", PlotStyle.Line, day => day.Weight);
        var smooth = new PlotSeries("7-day average", "InfoText", PlotStyle.Dashed, MovingAverage(measured.Points));
        var trend = Trend("lb", [measured, smooth], measured.Label, day => day.Weight) with { ConnectAcrossGaps = true, TightAxis = true };
        double? first = measured.Points.Count == 0 ? null : measured.Points.MinBy(point => point.Key).Value;
        double? last = measured.Points.Count == 0 ? null : measured.Points.MaxBy(point => point.Key).Value;
        var change = measured.Points.Count > 1 ? last - first : null;
        var prior = PreviousValues(day => day.Weight);
        var cards = new ReportCard[]
        {
            new("First weight", Format(first, "lb"), previous.HasValue ? $"Previous {Format(prior.FirstOrDefault(), "lb")}" : ""),
            new("Latest weight", Format(last, "lb"), previous.HasValue ? $"Previous {Format(prior.LastOrDefault(), "lb")}" : ""),
            new("Change", change is double value ? $"{value:+#,0.##;-#,0.##;0} lb" : "—", $"{measured.Points.Count:N0} weigh-ins")
        };
        return new("Weight history", Dates(), cards,
            "Points mark saved weigh-ins. The trend averages saved weights from the preceding seven days in the period, including each weigh-in date.", trend);
    }

    internal static IReadOnlyDictionary<int, double> MovingAverage(IReadOnlyDictionary<int, double> points)
    {
        var result = new Dictionary<int, double>();
        var window = new Queue<KeyValuePair<int, double>>();
        foreach (var point in points.OrderBy(point => point.Key))
        {
            while (window.TryPeek(out var first) && point.Key - first.Key >= 7) window.Dequeue();
            window.Enqueue(point);
            result.Add(point.Key, Mean(window.Select(item => item.Value)));
        }
        return result;
    }

    ReportTrend Trend(string unit, PlotSeries[] series, string comparisonLabel, Func<ReportDay, double?> difference,
        double? target = null, string targetLabel = "Current target")
    {
        List<PlotSeries> all = [.. series];
        if (target.HasValue) all.Add(new(targetLabel, "WarningText", PlotStyle.Dashed, new Dictionary<int, double>(), target));
        if (previous is ReportRange prior)
            all.Add(new($"Previous {comparisonLabel.ToLower(CultureInfo.CurrentCulture)}", "MutedText", PlotStyle.Dotted,
                Values(previousDays, prior, difference), IsPrevious: true));
        return new(range, previous, unit, all.ToArray());
    }

    PlotSeries Points(string label, string brush, PlotStyle style, Func<ReportDay, double?> value) =>
        new(label, brush, style, Values(currentDays, range, value));

    static IReadOnlyDictionary<int, double> Values(IEnumerable<ReportDay> days, ReportRange period, Func<ReportDay, double?> value) =>
        days.Select(day => (Offset: day.Date.DayNumber - period.Start.DayNumber, Value: EnergyBalance.Known(value(day))))
            .Where(point => point.Value.HasValue).ToDictionary(point => point.Offset, point => point.Value!.Value);

    double?[] PreviousValues(Func<ReportDay, double?> value) => previousDays.Select(value).Where(v => EnergyBalance.Known(v).HasValue).ToArray();

    ReportCard AverageCard(string label, PlotSeries series, Func<ReportDay, double?> value, string unit) =>
        Card(label, series, value, unit, Mean);

    ReportCard TotalCard(string label, PlotSeries series, Func<ReportDay, double?> value, string unit) =>
        Card(label, series, value, unit, values => values.Sum());

    ReportCard Card(string label, PlotSeries series, Func<ReportDay, double?> value, string unit, Func<IEnumerable<double>, double> aggregate)
    {
        var prior = PreviousValues(value);
        string detail = series.Points.Count == 1 ? "1 day" : $"{series.Points.Count:N0} days";
        if (previous.HasValue) detail += $" · Previous {Format(prior.Length > 0 ? aggregate(prior.Select(v => v!.Value)) : null, unit)}";
        return new(label, Format(series.Points.Count > 0 ? aggregate(series.Points.Values) : null, unit), detail);
    }

    string Dates() => previous is ReportRange period ? $"{range.Label}  ·  Previous {period.Label}" : range.Label;

    static double Mean(IEnumerable<double> items)
    {
        double mean = 0;
        int count = 0;
        foreach (double value in items)
        {
            count++;
            mean += value / count - mean / count;
        }
        return mean;
    }

    internal static string Format(double? value, string unit = "") => EnergyBalance.Known(value) is double number
        ? $"{number:#,0.##}{(unit.Length == 0 ? "" : " " + unit)}" : "—";
}
