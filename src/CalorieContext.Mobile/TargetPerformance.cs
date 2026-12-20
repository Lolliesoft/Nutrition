using Microsoft.Data.Sqlite;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

// Budget is the sum of seven dated calorie targets. A gap in targets or an unquantified
// entry must never look like spendable calories. Averages use complete logged days only.
internal sealed record CalorieBudget(double? Target, double? Logged, int TargetDays, int LoggedDays,
    int PartialDays, TrendAverage Average)
{
    internal double? Balance => PartialDays == 0 ? Target - (Logged ?? 0) : null;
    internal static CalorieBudget From(IReadOnlyList<TrendDay> week)
    {
        if (week.Count != 7) throw new ArgumentException("Choose a seven-day period.");
        return ForPeriod(week);
    }

    internal static CalorieBudget ForPeriod(IReadOnlyList<TrendDay> week)
    {
        if (week.Count is < 1 or > 31) throw new ArgumentException("Choose a week or month.");
        var targets = week.Where(d => d.Plan.Targets.Calories > 0).ToArray();
        var logged = week.Where(d => d.HasEntries).ToArray();
        return new(targets.Length == week.Count ? targets.Sum(d => d.Plan.Targets.Calories!.Value) : null,
            logged.Any(d => d.Calories.KnownEntries > 0) ? logged.Sum(d => d.Calories.KnownTotal) : null,
            targets.Length, logged.Length, logged.Count(d => !d.Calories.IsComplete),
            TrendAverage.FromCompleteDays(logged.Select(d => d.Calories)));
    }
}

internal sealed record WeeklyBalance(ReviewPeriod Period, CalorieBudget Budget)
{
    internal static string Kcal(double? amount) => amount is double n ? $"{n:#,##0.#} kcal" : "—";

    internal string Label(DateOnly today) => Budget.Target == null ? "Missing targets" :
        Budget.Balance is not double left ? "Incomplete entries" :
        $"{Kcal(Math.Abs(left))} {(left < 0 ? "over" : Period.Last < today ? "under" : "left")}";
}

internal sealed record TargetWeekMetric(GoalRow Row, WaterUnit Unit)
{
    private readonly GoalCell[] paired = Row.Cells.Where(c => c.Amount.HasValue && c.Target > 0).ToArray();
    internal int Count => paired.Length;
    internal double? LoggedMean => paired.Average(c => c.Amount);
    internal double? TargetMean => paired.Average(c => c.Target);
    internal int Met => paired.Count(c => Row.Name == "Calories"
        ? c.Mark is GoalMark.Below or GoalMark.At : c.Mark is GoalMark.At or GoalMark.Above);
    internal string Format(double? amount) => amount is not double value ? "—" : Row.Name switch
    {
        "Water" => Unit.Format((long)Math.Round(value, MidpointRounding.AwayFromZero)),
        "Calories" => Nutrition.FormatCalories(value),
        _ => Nutrition.FormatGrams(value)
    };

    internal string Difference(double? logged, double? target)
    {
        if (target is not > 0 || logged == null) return "—";
        double diff = Math.Round(logged.Value - target.Value, Row.Name == "Water" ? 0 : 1, MidpointRounding.AwayFromZero);
        return diff == 0 ? "On target" : $"{Format(Math.Abs(diff))} {(diff > 0 ? "over" : "under")}";
    }
}

internal sealed record TargetPerformance(ReviewPeriod Period, CalorieBudget Budget, TargetWeekMetric[] Comparisons)
{
    // Only remaining drafts count. Logged plans have already moved into the diary.
    internal LoggedNutrient Drafts { get; init; }
    internal double? ProjectedTotal => Drafts is { EntryCount: > 0, IsComplete: true } && Budget.PartialDays == 0
        ? (Budget.Logged ?? 0) + Drafts.KnownTotal : null;
    internal double? ProjectedBalance => Budget.Target - ProjectedTotal;

    internal static TargetPerformance From(RecapData recap) => new(recap.Period, CalorieBudget.From(recap.Days),
        GoalRow.Create(recap.Days, recap.Water, recap.Unit, null)
            .Select(row => new TargetWeekMetric(row, recap.Unit)).ToArray());
}

internal sealed partial class DiaryStore
{
    private static WeeklyBalance DashboardBudget(SqliteConnection db, SqliteTransaction tx, TargetDate selected)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var period = selected.Week?.Period ?? ReviewPeriod.Week(selected.Date, ReadOverviewSettings(command).Week);
        return new(period, CalorieBudget.From(ReadTargetDays(db, tx, period)));
    }

    // Keep each review on one SQLite snapshot. Only fetch the four numeric columns used by the charts.
    private static TrendDay[] ReadTargetDays(SqliteConnection db, SqliteTransaction tx, ReviewPeriod period)
    {
        var plans = PlansFor(db, tx, period.First, period.Last);
        var values = new LoggedNutrient[period.Count, 4];
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT day, calories, protein, carbs, fat FROM entries WHERE day BETWEEN $first AND $last ORDER BY day,id;";
        BindDateRange(cmd, period.First, period.Last);
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
        {
            int index = ReadDayKey(rows.GetString(0)).DayNumber - period.First.DayNumber;
            for (int i = 0; i < 4; i++)
                values[index, i] = values[index, i].Include(rows.IsDBNull(i + 1) ? null : rows.GetDouble(i + 1));
        }
        return Enumerable.Range(0, period.Count).Select(i =>
        {
            var date = period.First.AddDays(i);
            return new TrendDay(date, values[i, 0], values[i, 1], values[i, 2], values[i, 3]) { Plan = plans(date) };
        }).ToArray();
    }

    internal T WithReports<T>(Func<ReportStorage, T> action)
    {
        using var db = Open();
        return action(new ReportStorage(db));
    }

    internal T WithCorrections<T>(Func<DiaryCorrections, T> action)
    {
        using var db = Open();
        return action(new DiaryCorrections(db, true));
    }

    internal NutritionComparison ReadMonthReport(DateOnly selected) => ReadNutritionReport(MonthWindow.For(selected, PlanDay()));

    internal NutritionComparison ReadNutritionReport(MonthWindow window)
    {
        window.Validate();
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var plans = PlansFor(db, tx, window.Start, window.End);
        ScheduledValues Goal(DateOnly day)
        {
            var p = plans(day);
            return new(new(p.Targets.Calories, p.Targets.Protein, p.Targets.Carbs, p.Targets.Fat), p.Water);
        }
        var water = window.Ranges().SelectMany(r => ReadWeekWater(db, tx, r.First, r.Last))
            .ToDictionary(d => d.Day, d => (long)d.Millilitres);
        return MonthlyFoodStorage.Read(tx, window, true, Goal, water);
    }

    internal TargetPerformance ReadTargetBudget(ReviewPeriod period)
    {
        if (period.Count != 7) throw new ArgumentException("Choose a seven-day period.");
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var recap = new RecapData(ReadTargetDays(db, tx, period), ReadWeekWater(db, tx, period.First, period.Last),
            [], ReadWaterUnit(db, tx));
        var drafts = ReadDiaryRange(db, tx, period.First, period.Last, EntryDestination.Draft);
        return TargetPerformance.From(recap) with { Drafts = LoggedNutrient.ForDay(drafts, n => n.Calories) };
    }

    internal TargetPerformance[] ReadTargetHistory(DateOnly end, int weeks)
    {
        if (weeks is not (4 or 8 or 12)) throw new ArgumentOutOfRangeException(nameof(weeks));
        var start = end.AddDays(1 - weeks * 7);
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var days = ReadTargetDays(db, tx, new(start, end));
        var water = ReadWeekWater(db, tx, start, end);
        var unit = ReadWaterUnit(db, tx);
        return days.Chunk(7).Select(batch => TargetPerformance.From(new(batch,
            water.Where(d => d.Day >= batch[0].Date && d.Day <= batch[^1].Date).ToArray(), [], unit))).ToArray();
    }
}
