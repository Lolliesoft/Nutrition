using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string WaterTable = "water_entries";
    private const string WaterColumns = "id, day, millilitres, minute_added";
    private const string WaterGoalKey = "water_goal_ml";

    private static void CreateWaterTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {WaterTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                millilitres INTEGER NOT NULL CHECK (typeof(millilitres) = 'integer'
                    AND millilitres BETWEEN 1 AND {WaterEntry.MaxMillilitres}),
                minute_added INTEGER NOT NULL CHECK (typeof(minute_added) = 'integer'
                    AND minute_added BETWEEN 0 AND 1439)
            );
            CREATE INDEX water_entries_day ON {WaterTable} (day);
            """;
        command.ExecuteNonQuery();
    }

    internal WaterDay ReadWaterDay(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadWaterDay(db, transaction, day);
    }

    private static WaterDay ReadWaterDay(SqliteConnection db, SqliteTransaction transaction, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {WaterColumns} FROM {WaterTable} WHERE day = $day ORDER BY id;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        var entries = new List<WaterEntry>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                int amount = reader.GetInt32(2);
                int minute = reader.GetInt32(3);
                if (!WaterEntry.IsValidAmount(amount) || minute is < 0 or >= 1440)
                    throw new InvalidDataException("The diary contains an unreadable water entry.");
                entries.Add(new WaterEntry(reader.GetInt64(0), day, amount, minute));
            }
        }
        return new WaterDay(entries, ReadWaterGoal(db, transaction));
    }

    private static IReadOnlyList<WaterDayTotal> ReadWeekWater(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT day, SUM(millilitres) FROM {WaterTable}
            WHERE day BETWEEN $first AND $last GROUP BY day ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var reader = command.ExecuteReader();
        var totals = new List<WaterDayTotal>();
        while (reader.Read())
            totals.Add(new WaterDayTotal(ReadDayKey(reader.GetString(0)), reader.GetInt64(1)));
        return totals;
    }

    private static int? ReadWaterGoal(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        double? amount = ReadNumberSetting(db, transaction, WaterGoalKey);
        return amount is > 0 and <= WaterEntry.MaxMillilitres && Math.Truncate(amount.Value) == amount
            ? (int)amount.Value : null;
    }

    internal void SaveWaterGoal(int? goal)
    {
        if (goal.HasValue && !WaterEntry.IsValidAmount(goal.Value))
            throw new ArgumentOutOfRangeException(nameof(goal));
        SaveNumberSetting(WaterGoalKey, goal);
    }

    internal void SaveWater(WaterEntry entry)
    {
        if (!WaterEntry.IsValidAmount(entry.Millilitres) || entry.MinuteAdded is < 0 or >= 1440 || entry.Id < 0)
            throw new ArgumentOutOfRangeException(nameof(entry));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = entry.Id == 0
            ? $"INSERT INTO {WaterTable} (day, millilitres, minute_added) VALUES ($day, $amount, $minute);"
            : $"UPDATE {WaterTable} SET millilitres = $amount WHERE id = $id AND day = $day;";
        if (entry.Id == 0)
            command.Parameters.AddWithValue("$minute", entry.MinuteAdded);
        else
            command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        command.Parameters.AddWithValue("$amount", entry.Millilitres);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This water entry is no longer available.");
    }

    internal void DeleteWater(WaterEntry entry)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"DELETE FROM {WaterTable} WHERE id = $id AND day = $day;";
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This water entry is no longer available.");
    }
}
