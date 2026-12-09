using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record HealthLabResult(long Id, DateOnly Day, string Test, string Result, string Unit, string ReferenceRange, string Source)
{
    internal const int TestLimit = 120;
    public const int ResultLimit = 120;
    public const int UnitLimit = 40;
    public const int DetailLimit = 160;

    public string ReportedValue => Unit.Length == 0 ? Result : $"{Result} {Unit}";
    public string Details => string.Join(" · ", new[] { Day.ToString("d"), Source }.Where(text => text.Length > 0));
    public string ReferenceText => $"Reference range · {ReferenceRange}";
    public bool HasReferenceRange => ReferenceRange.Length > 0;
    public string EditDescription => $"Edit {Test}, {Day:d}";
    public string TrendDescription => $"View trend for {Test}, {Day:d}";

    internal bool HasValidFields => Test.Length <= TestLimit && !string.IsNullOrWhiteSpace(Test) &&
        Result.Length <= ResultLimit && !string.IsNullOrWhiteSpace(Result) && Unit.Length <= UnitLimit &&
        ReferenceRange.Length <= DetailLimit && Source.Length <= DetailLimit;
}

internal sealed partial class DiaryStore
{
    private const string LabResultsTable = "lab_results";
    private const string LabResultColumns = "id, day, test_name, result, unit, reference_range, source";
    private const string InsertLabResult = $"""
        INSERT INTO {LabResultsTable} (day, test_name, result, unit, reference_range, source)
        VALUES ($day, $test, $result, $unit, $range, $source) RETURNING id;
        """;
    private const string UnchangedLabResult = """
        id = $id AND day = $oldDay AND test_name = $oldTest AND result = $oldResult
        AND unit = $oldUnit AND reference_range = $oldRange AND source = $oldSource
        """;

    private static void CreateLabResults(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {LabResultsTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                test_name TEXT NOT NULL,
                result TEXT NOT NULL,
                unit TEXT NOT NULL,
                reference_range TEXT NOT NULL,
                source TEXT NOT NULL
            );
            CREATE INDEX ix_lab_results_day ON {LabResultsTable}(day);
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<HealthLabResult> ReadLabResults()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadLabResults(command);
    }

    private static List<HealthLabResult> ReadLabResults(SqliteCommand command)
    {
        command.CommandText = $"SELECT {LabResultColumns} FROM main.{LabResultsTable} ORDER BY day DESC, id DESC;";
        var records = new List<HealthLabResult>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not (long and > 0) || rows.GetValue(1) is not string day ||
                rows.GetValue(2) is not string test || rows.GetValue(3) is not string result ||
                rows.GetValue(4) is not string unit || rows.GetValue(5) is not string range || rows.GetValue(6) is not string source)
                throw new InvalidDataException("The diary contains an unreadable lab result.");
            var item = new HealthLabResult(rows.GetInt64(0), ReadDayKey(day), test, result, unit, range, source);
            if (!item.HasValidFields)
                throw new InvalidDataException("The diary contains an unreadable lab result.");
            records.Add(item);
        }
        return records;
    }

    internal long SaveLabResult(HealthLabResult item, HealthLabResult? original = null)
    {
        var clean = CleanLabResult(item);
        using var db = Open();
        using var command = db.CreateCommand();
        BindLabResult(command, clean);
        if (original is null)
        {
            command.CommandText = InsertLabResult;
            return (long)command.ExecuteScalar()!;
        }

        BindPreviousLabResult(command, original);
        command.CommandText = $"""
            UPDATE {LabResultsTable} SET day = $day, test_name = $test, result = $result, unit = $unit,
                reference_range = $range, source = $source WHERE {UnchangedLabResult};
            """;
        EnsureLabResultChanged(command);
        return original.Id;
    }

    internal void SaveLabPanel(IReadOnlyList<HealthLabResult> results)
    {
        if (results.Count == 0)
            throw new ArgumentException("Enter at least one reported result.");
        var cleaned = results.Select(CleanLabResult).ToArray();
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertLabResult;
        foreach (var result in cleaned)
        {
            command.Parameters.Clear();
            BindLabResult(command, result);
            command.ExecuteScalar();
        }
        transaction.Commit();
    }

    private static HealthLabResult CleanLabResult(HealthLabResult item)
    {
        var clean = item with
        {
            Test = item.Test.Trim(), Result = item.Result.Trim(), Unit = item.Unit.Trim(),
            ReferenceRange = item.ReferenceRange.Trim(), Source = item.Source.Trim()
        };
        if (!clean.HasValidFields)
            throw new ArgumentException("Enter a test name and result within the field lengths.");
        return clean;
    }

    private static void BindLabResult(SqliteCommand command, HealthLabResult result)
    {
        command.Parameters.AddWithValue("$day", DayKey(result.Day));
        command.Parameters.AddWithValue("$test", result.Test);
        command.Parameters.AddWithValue("$result", result.Result);
        command.Parameters.AddWithValue("$unit", result.Unit);
        command.Parameters.AddWithValue("$range", result.ReferenceRange);
        command.Parameters.AddWithValue("$source", result.Source);
    }

    internal void DeleteLabResult(HealthLabResult original)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        BindPreviousLabResult(command, original);
        command.CommandText = $"DELETE FROM {LabResultsTable} WHERE {UnchangedLabResult};";
        EnsureLabResultChanged(command);
    }

    private static void BindPreviousLabResult(SqliteCommand command, HealthLabResult original)
    {
        command.Parameters.AddWithValue("$id", original.Id);
        command.Parameters.AddWithValue("$oldDay", DayKey(original.Day));
        command.Parameters.AddWithValue("$oldTest", original.Test);
        command.Parameters.AddWithValue("$oldResult", original.Result);
        command.Parameters.AddWithValue("$oldUnit", original.Unit);
        command.Parameters.AddWithValue("$oldRange", original.ReferenceRange);
        command.Parameters.AddWithValue("$oldSource", original.Source);
    }

    private static void EnsureLabResultChanged(SqliteCommand command)
    {
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This lab result has changed. Reopen it to refresh the record.");
    }
}
