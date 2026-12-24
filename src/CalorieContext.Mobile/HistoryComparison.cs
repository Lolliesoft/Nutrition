namespace CalorieContext.Mobile;

// Only comparable readings enter the averages. A partial subtotal still appears
// in the list, alongside the number of foods that reported a value.
internal sealed record HistoryPoint(DateOnly Day, double? Value, string Amount, string Detail, double? Second = null)
{
    internal static HistoryPoint NutritionDay(DateOnly day, DiaryEntry[] entries, DiaryNutrient metric)
    {
        var value = LoggedNutrient.ForDay(entries, metric.Read);
        var shown = new DiaryNutrientTotal(metric, value);
        return new(day, value.EntryCount > 0 && value.IsComplete ? value.Subtotal : null, shown.Amount,
            value.EntryCount == 0 ? "No diary entries" : shown.Coverage ?? $"{entries.Length} logged");
    }

    internal static HistoryPoint Connected(ConnectedDay day, WeightUnit unit)
    {
        if (day.Reading is not { State: HealthReadState.Available, Value: { } value } row ||
            row.Info.Metric == HealthMeasure.BloodPressure && value.Diastolic == null)
            return new(day.Date, null, "—", day.Reading?.State == HealthReadState.Available ? "Incomplete reading" : day.Detail);
        return new(day.Date, value.Number, value.Format(row.Info.Metric, unit), value.Sources, value.Diastolic);
    }
}

internal sealed record PeriodPair(HistoryPoint Current, HistoryPoint Prior)
{
    private string DateFormat => Current.Day.Year == Prior.Day.Year ? "MMM d" : "MMM d, yyyy";
    public string CurrentDate => Current.Day.ToString(DateFormat);
    public string PriorDate => Prior.Day.ToString(DateFormat);
    public string CurrentInfo => Current.Detail;
    public string PriorInfo => Prior.Detail;
}

internal sealed record HistoryComparison(HistoryPoint[] Current, HistoryPoint[] Prior, double? Reference = null)
{
    internal static readonly DiaryNutrient[] Metrics =
        [new(-1, "Calories", "kcal", n => n.Calories), ..DiaryNutrient.Macros, ..DiaryNutrient.Optional];
    internal static readonly int[] Lengths = [7, 14, 30, 90, 180, 365];
    internal double? CurrentAverage => Current.Average(x => x.Value);
    internal double? PriorAverage => Prior.Average(x => x.Value);
    internal double? Difference => CurrentAverage - PriorAverage;
    internal static int GroupSize(int days) => days switch { > 180 => 14, > 90 => 7, > 30 => 3, _ => 1 };
    internal static double?[] Bars(HistoryPoint[] points) =>
        points.Chunk(GroupSize(points.Length)).Select(chunk => chunk.Average(point => point.Value)).ToArray();
    internal double Peak => Bars(Current).Concat(Bars(Prior)).Max() ?? 0;
    internal double? ChangePercent => PriorAverage > 0 ? Difference / PriorAverage * 100 : null;
    internal PeriodPair[] Pairs => Current.Zip(Prior, (a, b) => new PeriodPair(a, b)).Reverse().ToArray();

    internal static HistoryComparison ForNutrition(DateOnly end, int length, DiaryNutrient metric,
        IEnumerable<DiaryEntry> foods, double? reference)
    {
        var start = BiometricHistory.Start(end, length * 2);
        var days = foods.Where(f => f.Day >= start && f.Day <= end).GroupBy(f => f.Day).ToDictionary(g => g.Key, g => g.ToArray());
        var points = Enumerable.Range(0, end.DayNumber - start.DayNumber + 1).Select(i => start.AddDays(i))
            .Select(d => HistoryPoint.NutritionDay(d, days.GetValueOrDefault(d) ?? [], metric)).ToArray();
        var count = Math.Min(length, points.Length);
        return new(points[^count..], points[..^count], reference);
    }

    internal static async Task<HistoryComparison> ForConnectionAsync(DateOnly end, int length, DateOnly today,
        HealthMeasureInfo metric, WeightUnit unit, Func<DateOnly, HealthMeasureInfo[], CancellationToken, Task<HealthRead[]>> read,
        CancellationToken token)
    {
        if (length is not (7 or 14)) throw new ArgumentOutOfRangeException(nameof(length));
        var days = new HistoryPoint[length * 2];
        for (int i = days.Length - 1; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            var date = end.AddDays(i + 1 - days.Length);
            var value = HealthConnectSummary.InRange(date, today)
                ? (await read(date, [metric], token)).SingleOrDefault() : null;
            token.ThrowIfCancellationRequested();
            days[i] = HistoryPoint.Connected(new(date, value), unit);
        }
        return new(days[length..], days[..length]);
    }
}

internal sealed record AdvisorDay(DateOnly Day, PlanReview Review)
{
    public string Date => Day.ToString("ddd, MMM d");
    public string Summary => Review.Alerts.Count == 0 ? "View checks" : $"{Review.Alerts.Count} to review";
    public string Preview => Review.Alerts.FirstOrDefault() ?? (Review.Details.Count == 0
        ? "No active checks for these foods" : "No alerts in the available data");
}

internal sealed record AdvisorHistory(AdvisorDay[] Days, string[] Highlights)
{
    internal static AdvisorHistory Create(IEnumerable<DiaryEntry> foods, HealthAdvisorSettings advisor,
        IReadOnlySet<string> marked, DiaryTargets targets)
    {
        var groups = foods.GroupBy(x => x.Day).OrderByDescending(g => g.Key).ToArray();
        var results = groups.Select(g => new AdvisorDay(g.Key,
            PlanReview.Create(new(g.ToArray(), [], targets), advisor, marked))).ToArray();
        var highlights = new List<string>();
        foreach (var goal in NutrientGoal.ForAdvisor(advisor).Where(g => g.Reference.HasValue))
        {
            var totals = groups.Select(g => LoggedNutrient.ForDay(g, goal.Nutrient)).ToArray();
            int above = totals.Count(t => t.Subtotal > goal.Reference);
            int uncertain = totals.Count(t => !t.IsComplete && !(t.Subtotal > goal.Reference));
            highlights.Add($"{goal.Nutrient.DisplayName} · {goal.Description}\n{DiaryStreak.Format(above)} above · {DiaryStreak.Format(uncertain)} with insufficient data");
        }
        var flagged = groups.SelectMany(g => g).Select(e => (Entry: e, Key: ProblemFood.KeyFor(e)))
            .Where(x => x.Key != null && marked.Contains(x.Key)).GroupBy(x => x.Key)
            .Select(g => (g.First().Entry.Name, Days: g.Select(x => x.Entry.Day).Distinct().Count()))
            .OrderByDescending(x => x.Days).Take(5);
        foreach (var food in flagged)
            highlights.Add($"{food.Name} · marked as a problem food on your list\nLogged on {DiaryStreak.Format(food.Days)}");
        return new(results, highlights.ToArray());
    }
}

internal sealed partial class DiaryStore
{
    internal HistoryComparison ReadComparison(DateOnly end, int length, DiaryNutrient metric)
    {
        if (!HistoryComparison.Lengths.Contains(length)) throw new ArgumentOutOfRangeException(nameof(length));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var targets = PlanFor(db, tx, end).Targets;
        var advisor = ReadHealthAdvisorSettings(db, tx);
        double? reference = metric.Name switch
        {
            "Calories" => targets.Calories, "Protein" => targets.Protein, "Carbs" => targets.Carbs, "Fat" => targets.Fat,
            _ => NutrientGoal.ForAdvisor(advisor).FirstOrDefault(g => g.Nutrient.Read == metric.Read)?.Reference
        };
        return HistoryComparison.ForNutrition(end, length, metric,
            ReadDiaryRange(db, tx, BiometricHistory.Start(end, 2 * length), end), reference);
    }

    internal AdvisorHistory ReadAdvisorHistory(DateOnly end, int length)
    {
        if (!HistoryComparison.Lengths.Contains(length)) throw new ArgumentOutOfRangeException(nameof(length));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var entries = ReadDiaryRange(db, tx, NutrientTrendReport.FirstDay(end, length), end);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var marked = ReadProblemFoods(cmd).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        return AdvisorHistory.Create(entries, ReadHealthAdvisorSettings(db, tx), marked, PlanFor(db, tx, end).Targets);
    }
}
