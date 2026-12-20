using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

// Read the recorded portions, never current catalog values. Retain food names only for
// interactive review. Neither export receives the underlying food rows.
internal static class MonthlyFoodStorage
{
    private const string WindowsSaved = "meal_plan_comparison_totals";
    private static readonly string Totals = string.Join(", ", new[] { "calories", "protein", "carbs", "fat" }
        .Select(field => $"CASE WHEN count({field})=count(*) AND min({field})>=0 THEN sum({field}) END"));

    internal static TrainingReport ReadTraining(SqliteTransaction tx, DateOnly end, int length,
        IReadOnlyDictionary<DateOnly, long> water, IEnumerable<(DateOnly Date, TrainingSession Session)> activities)
    {
        var first = TrainingReport.Earliest(end, length);
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT day,{Totals} FROM entries WHERE day BETWEEN $first AND $last GROUP BY day";
        BindRange(cmd, first, end);
        var meals = new Dictionary<DateOnly, ScheduledMacros>();
        using (var row = cmd.ExecuteReader())
            while (row.Read())
                meals.Add(Day(row), new(Amount(row, 1), Amount(row, 2), Amount(row, 3), Amount(row, 4)));
        var byDate = activities.ToLookup(item => item.Date, item => item.Session);
        var days = new List<TrainingDay>();
        for (int i = first.DayNumber; i <= end.DayNumber; i++)
        {
            var date = DateOnly.FromDayNumber(i);
            days.Add(new(date, meals.GetValueOrDefault(date),
                water.TryGetValue(date, out long ml) && ml > 0 ? ml : null, byDate[date].ToArray()));
        }
        return new(days.ToArray(), length);
    }

    internal static void RecordWindowsPlan(SqliteTransaction tx, string day)
    {
        // Create this optional table lazily to keep older Windows diaries readable.
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {WindowsSaved} (
                day TEXT PRIMARY KEY, calories REAL, protein REAL, carbs REAL, fat REAL
            ) WITHOUT ROWID;
            INSERT OR IGNORE INTO {WindowsSaved}(day,calories,protein,carbs,fat)
            SELECT day,{Totals} FROM meal_plan_entries WHERE day=$day GROUP BY day;
            """;
        cmd.Parameters.AddWithValue("$day", day);
        cmd.ExecuteNonQuery();
    }

    internal static NutritionComparison Read(SqliteTransaction tx, MonthWindow window, bool android,
        Func<DateOnly, ScheduledValues> targets, IReadOnlyDictionary<DateOnly, long> water)
    {
        window.Validate();
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT 1 FROM sqlite_master WHERE type='table' AND name='{WindowsSaved}'";
        var saved = android ? ReadDays("plan_reference_entries") :
            cmd.ExecuteScalar() != null ? ReadDays(WindowsSaved) : new Dictionary<DateOnly, ScheduledMacros>();
        var drafts = ReadDays(android ? "planned_entries" : "meal_plan_entries");
        var fields = NutritionField.Additional.ToArray();
        var logs = ReadFood(tx, window, fields, android);
        var days = new List<NutritionDate>();
        foreach (var (start, end) in window.Ranges())
        for (int i = start.DayNumber; i <= end.DayNumber; i++)
        {
            var date = DateOnly.FromDayNumber(i);
            bool hasSaved = saved.TryGetValue(date, out var plan);
            bool selected = date >= window.Start && date <= window.End;
            var log = logs.GetValueOrDefault(date);
            var result = new NutritionDate(date, log?.Macros, plan ?? drafts.GetValueOrDefault(date),
                hasSaved, selected ? targets(date) : new(new(null, null, null, null), null),
                water.TryGetValue(date, out long ml) && ml > 0 ? ml : null);
            if (log != null) result = result with { Nutrients = log.Values, Gaps = log.Gaps.ToArray(), Portions = log.Portions.ToArray() };
            days.Add(result);
        }
        return NutritionComparison.Create(window, days, fields);

        Dictionary<DateOnly, ScheduledMacros> ReadDays(string table)
        {
            cmd.CommandText = $"SELECT day,{Totals} FROM {table} WHERE day BETWEEN $first AND $last GROUP BY day";
            BindRange(cmd, window.Start, window.End);
            using var reader = cmd.ExecuteReader();
            var result = new Dictionary<DateOnly, ScheduledMacros>();
            while (reader.Read())
                result.Add(Day(reader), new(Amount(reader, 1), Amount(reader, 2), Amount(reader, 3), Amount(reader, 4)));
            return result;
        }
    }

    private static DateOnly Day(SqliteDataReader reader) =>
        DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void BindRange(SqliteCommand command, DateOnly start, DateOnly end)
    {
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$first", start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$last", end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    private static double? Amount(SqliteDataReader row, int col)
    {
        if (row.IsDBNull(col)) return null;
        var type = row.GetFieldType(col);
        if (type != typeof(long) && type != typeof(double)) return null;
        double n = row.GetDouble(col);
        return double.IsFinite(n) && n >= 0 ? n : null;
    }

    private sealed class Log(NutritionField[] fields)
    {
        public ScheduledMacros Macros { get; private set; } = new(0, 0, 0, 0);
        public Dictionary<string, double?> Values { get; } = fields.ToDictionary(f => f.Name, _ => (double?)0);
        public List<MissingFood> Gaps { get; } = [];
        public List<RecordedPortion> Portions { get; } = [];

        public void Add(SqliteDataReader row, bool android)
        {
            List<string>? missing = null;
            double? AddValue(string name, double? sum, double? amount)
            {
                if (amount == null) (missing ??= []).Add(name);
                return sum + amount is double n && double.IsFinite(n) ? n : null;
            }
            var amounts = new double?[NutritionField.Food.Count];
            for (int i = 0; i < 4; i++) amounts[i] = Amount(row, i + 3);
            Macros = new(AddValue("Calories", Macros.Calories, amounts[0]),
                AddValue("Protein", Macros.Protein, amounts[1]),
                AddValue("Carbs", Macros.Carbs, amounts[2]),
                AddValue("Fat", Macros.Fat, amounts[3]));

            using var details = ReadDetails(row);
            int column = 8;
            foreach (var field in fields)
            {
                double? value = null;
                if (!android && field.WindowsColumn != null)
                    value = Amount(row, column++);
                else if (details?.RootElement is { ValueKind: JsonValueKind.Object } json &&
                    json.TryGetProperty(field.Property, out var token) && token.ValueKind == JsonValueKind.Number &&
                    token.TryGetDouble(out double amount) && double.IsFinite(amount) && amount >= 0)
                    value = amount;
                amounts[field.Index] = value;
                Values[field.Name] = AddValue(field.Name, Values[field.Name], value);
            }
            var id = row.GetInt64(row.FieldCount - 1);
            var meal = row.GetString(1);
            var name = row.GetString(2);
            int mask = details?.RootElement is { ValueKind: JsonValueKind.Object } obj &&
                obj.TryGetProperty("Corrections", out var flags) && flags.ValueKind == JsonValueKind.Number &&
                flags.TryGetInt32(out int bits) && bits is >= 0 and <= 0xFFFFFF ? bits : 0;
            var unit = row.FieldCount - 4;
            var portion = "Logged portion";
            if (!row.IsDBNull(unit + 2)) portion = $"{row.GetDouble(unit + 2):G} g";
            else if (!row.IsDBNull(unit) && !row.IsDBNull(unit + 1))
            {
                var count = row.GetDouble(unit + 1);
                var label = row.GetString(unit);
                portion = label is "g" or "mL" or "oz" ? $"{count:G} {label}" :
                    count == 1 ? label : $"{count:G} × {label}";
            }
            Portions.Add(new(id, meal, name, amounts, mask, portion));
            if (missing != null) Gaps.Add(new(meal, name, missing.ToArray()) { EntryId = id });
        }

        private static JsonDocument? ReadDetails(SqliteDataReader row)
        {
            if (row.IsDBNull(7)) return null;
            try { return JsonDocument.Parse(row.GetString(7)); }
            catch (JsonException) { return null; }
        }
    }

    internal static AdvisorInsights ReadInsights(SqliteTransaction tx, DateOnly end, int length, bool android,
        PersonalGoal[] advisor, double? mealCarbs)
    {
        var goals = new ReportStorage(tx.Connection!).ReadGoals(tx);
        var first = AdvisorInsights.Earliest(end, length);
        var last = AdvisorInsights.Through(end);
        var fields = NutritionField.Additional.ToArray();
        Dictionary<DateOnly, RecordedPortion[]> Range(DateOnly from, bool planned) =>
            ReadFood(tx, new(from, last, null, null), fields, android, planned)
                .ToDictionary(pair => pair.Key, pair => pair.Value.Portions.ToArray());
        return new(end, length, goals, advisor, mealCarbs, Range(first, false), Range(end, true));
    }

    internal static AdvisorReview ReadReview(SqliteTransaction tx, DateOnly end, bool android,
        PersonalGoal[] advisor, double? mealCarbs)
    {
        var goals = new ReportStorage(tx.Connection!).ReadGoals(tx);
        if (goals.Length == 0 && advisor.Length == 0 && mealCarbs is not > 0)
            return new(end, goals, advisor, mealCarbs, [], []);
        var fields = NutritionField.Additional.ToArray();
        var first = end.AddDays(-Math.Min(59, end.DayNumber));
        var history = ReadFood(tx, new(first, end, null, null), fields, android)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Portions.ToArray());
        var plan = ReadFood(tx, new(end, end, null, null), fields, android, planned: true);
        return new(end, goals, advisor, mealCarbs, history, plan.GetValueOrDefault(end)?.Portions.ToArray() ?? []);
    }

    private static Dictionary<DateOnly, Log> ReadFood(SqliteTransaction tx, MonthWindow window, NutritionField[] fields,
        bool android, bool planned = false)
    {
        string table = !planned ? "entries" : android ? "planned_entries" : "meal_plan_entries";
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        string columns = android ? "nutrition_details" : "additional_nutrients," +
            string.Join(",", fields.Where(f => f.WindowsColumn != null).Select(f => f.WindowsColumn));
        cmd.CommandText = $"""
            SELECT day,meal,name,calories,protein,carbs,fat,{columns},serving,quantity,{(android ? "grams" : "NULL")},id
            FROM {table} WHERE day BETWEEN $first AND $last ORDER BY day,id
            """;
        var logs = new Dictionary<DateOnly, Log>();
        foreach (var (first, last) in window.Ranges())
        {
            BindRange(cmd, first, last);
            using var row = cmd.ExecuteReader();
            while (row.Read())
            {
                var day = Day(row);
                if (!logs.TryGetValue(day, out var log)) logs.Add(day, log = new Log(fields));
                log.Add(row, android);
            }
        }
        return logs;
    }
}
