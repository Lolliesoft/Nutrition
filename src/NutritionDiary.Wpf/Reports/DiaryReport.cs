using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal readonly record struct ReportRange(DateOnly Start, DateOnly End)
{
    public int Days => End.DayNumber - Start.DayNumber + 1;
    public DateOnly DateAt(int offset) => Start.AddDays(offset);
    public bool Contains(DateOnly day) => day >= Start && day <= End;
    public string Label => Start == End ? End.ToString("d") : $"{Start:d} – {End:d}";

    public static ReportRange EndingOn(DateOnly end, int days) =>
        new(DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - days + 1)), end);

    public static ReportRange EndingOnMonths(DateOnly end, int months)
    {
        int monthsSinceJanuary1 = (end.Year - 1) * 12 + end.Month - 1;
        var start = monthsSinceJanuary1 < months ? DateOnly.MinValue : end.AddMonths(-months).AddDays(1);
        return new(start, end);
    }

    public ReportRange? Previous() => Start.DayNumber < Days ? null : new(Start.AddDays(-Days), Start.AddDays(-1));
    public static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

internal sealed record ReportMeal(string Name, long Entries, Nutrients Nutrition);

internal sealed class ReportDay(DateOnly date)
{
    public DateOnly Date { get; } = date;
    public List<ReportMeal> Meals { get; } = [];
    public Nutrients? Nutrition { get; set; }
    public double? ExerciseMinutes { get; set; }
    public double? ExerciseCalories { get; set; }
    public double? ActiveCalories { get; set; }
    public double? OtherExerciseCalories { get; set; }
    public double? Water { get; set; }
    public double? Steps { get; set; }
    public double? Weight { get; set; }
    public double? NetCalories => EnergyBalance.Net(Nutrition?.Calories, ExerciseCalories ?? 0);
}

internal sealed record MacroBreakdown(int RecordedDays, double Carbs, double Protein, double Fat)
{
    public double Calories => Carbs + Protein + Fat;

    public static MacroBreakdown Calculate(IEnumerable<ReportDay> days)
    {
        int count = 0;
        double carbs = 0, protein = 0, fat = 0;
        foreach (var day in days)
        {
            if (day.Nutrition is not { Carbs: double c, Protein: double p, Fat: double f }
                || !double.IsFinite(c * 4 + p * 4 + f * 9) || c < 0 || p < 0 || f < 0) continue;
            count++;
            carbs += (c * 4 - carbs) / count;
            protein += (p * 4 - protein) / count;
            fat += (f * 9 - fat) / count;
        }
        return new(count, carbs, protein, fat);
    }
}

internal sealed class DiaryReport
{
    readonly Dictionary<DateOnly, ReportDay> days = [];
    readonly Dictionary<string, double> targets = [];

    public ReportDay? Day(DateOnly date) => days.GetValueOrDefault(date);
    public IEnumerable<ReportDay> Within(ReportRange range) => days.Values.Where(day => range.Contains(day.Date));
    public double? Target(string? key) => key != null && targets.TryGetValue(key, out var value) && value > 0
        ? EnergyBalance.Known(value) : null;

    internal static DiaryReport Read(SqliteConnection connection, ReportRange range, string nutrientFields)
    {
        var report = new DiaryReport();
        using var transaction = connection.BeginTransaction(deferred: true);

        ReportDay Day(SqliteDataReader row)
        {
            var date = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!report.days.TryGetValue(date, out var day)) report.days.Add(date, day = new(date));
            return day;
        }

        void Read(string sql, Action<SqliteDataReader> read)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$start", ReportRange.Key(range.Start));
            command.Parameters.AddWithValue("$end", ReportRange.Key(range.End));
            using var rows = command.ExecuteReader();
            while (rows.Read()) read(rows);
        }

        // Preserve the diary's unknown-total rule for every nutrient in each meal.
        var totals = string.Join(", ", nutrientFields.Split(',').Select(field =>
            $"CASE WHEN count({field}) = count(*) THEN sum({field}) END"));
        Read($"SELECT day, meal, count(*), {totals} FROM entries WHERE day BETWEEN $start AND $end GROUP BY day, meal", row =>
        {
            var nutrients = Nutrients.From(Enumerable.Range(3, 10).Select(i => Value(row, i)).ToArray());
            Day(row).Meals.Add(new(row.GetString(1), row.GetInt64(2), nutrients));
        });
        foreach (var day in report.days.Values) day.Nutrition = Nutrients.Sum(day.Meals.Select(meal => meal.Nutrition));

        Read("SELECT day, minutes, calories, energy_method FROM exercises WHERE day BETWEEN $start AND $end", row =>
        {
            var day = Day(row);
            double calories = row.GetDouble(2);
            day.ExerciseMinutes = (day.ExerciseMinutes ?? 0) + row.GetDouble(1);
            day.ExerciseCalories = (day.ExerciseCalories ?? 0) + calories;
            if (EnergyBalance.IsActive(row.GetString(3))) day.ActiveCalories = (day.ActiveCalories ?? 0) + calories;
            else day.OtherExerciseCalories = (day.OtherExerciseCalories ?? 0) + calories;
        });
        Read("SELECT day, water FROM daily WHERE day BETWEEN $start AND $end", row => Day(row).Water = Value(row, 1));
        Read("SELECT day, weight, steps FROM checkins WHERE day BETWEEN $start AND $end AND (weight IS NOT NULL OR steps IS NOT NULL)", row =>
        {
            var day = Day(row);
            day.Weight = Value(row, 1);
            day.Steps = Value(row, 2);
        });
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT key, value FROM settings";
            using var rows = command.ExecuteReader();
            while (rows.Read()) report.targets.Add(rows.GetString(0), rows.GetDouble(1));
        }
        transaction.Commit();
        return report;
    }

    static double? Value(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : EnergyBalance.Known(row.GetDouble(column));
}
