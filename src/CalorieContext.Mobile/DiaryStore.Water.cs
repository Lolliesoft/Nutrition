using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string WaterTable = "water_entries";
    private const string WaterColumns = "id, day, millilitres, minute_added";
    private const string WaterTransferTable = "water_daily_totals";
    private const string WaterTransferColumns = "day, millilitres";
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

    private static void CreateWaterTransferTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {WaterTransferTable} (
                day TEXT NOT NULL PRIMARY KEY,
                millilitres INTEGER NOT NULL CHECK (typeof(millilitres) = 'integer'
                    AND millilitres BETWEEN 0 AND {WaterDiaryTransfer.MaxMillilitres})
            );
            """;
        command.ExecuteNonQuery();
    }

    internal WaterDay ReadWaterDay(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadWaterDay(db, transaction, day, PlanFor(db, transaction, day));
    }

    private static WaterDay ReadWaterDay(SqliteConnection db, SqliteTransaction transaction, DateOnly day, DayPlan plan)
    {
        var unit = ReadWaterUnit(db, transaction);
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
                entries.Add(new WaterEntry(reader.GetInt64(0), day, amount, minute) { Unit = unit });
            }
        }
        command.CommandText = $"SELECT millilitres FROM {WaterTransferTable} WHERE day = $day;";
        if (command.ExecuteScalar() is long fromWindows && fromWindows > 0)
            entries.Insert(0, new WaterEntry(0, day, fromWindows, null) { Unit = unit });
        return new WaterDay(entries, plan.Water, unit);
    }

    private static IReadOnlyList<WaterDayTotal> ReadWeekWater(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last) =>
        ReadWaterTransfer(db, transaction, first, last).Where(day => day.Millilitres > 0)
            .Select(day => new WaterDayTotal(day.Day, day.Millilitres)).ToArray();

    private static DiaryTransferWater[] ReadWaterTransfer(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT day, SUM(millilitres) FROM (
                SELECT day, millilitres FROM {WaterTable} WHERE day BETWEEN $first AND $last
                UNION ALL
                SELECT day, millilitres FROM {WaterTransferTable} WHERE day BETWEEN $first AND $last
            )
            GROUP BY day ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var reader = command.ExecuteReader();
        var totals = new List<DiaryTransferWater>();
        while (reader.Read())
            totals.Add(new(ReadDayKey(reader.GetString(0)), reader.GetInt64(1)));
        return totals.ToArray();
    }

    private static WaterDiaryChange[] PlanWaterImport(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<DiaryTransferWater> incoming)
    {
        if (incoming.Count == 0)
            return [];
        var local = ReadWaterTransfer(db, transaction, incoming.Min(row => row.Day), incoming.Max(row => row.Day))
            .ToDictionary(row => row.Day, row => row.Millilitres);
        return WaterDiaryTransfer.Compare(incoming, local);
    }

    private static void ReplaceWaterTotal(SqliteConnection db, SqliteTransaction transaction, WaterDiaryChange change)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$day", DayKey(change.Day));
        command.CommandText = $"DELETE FROM {WaterTable} WHERE day = $day;";
        command.ExecuteNonQuery();
        command.CommandText = $"""
            INSERT INTO {WaterTransferTable} (day, millilitres) VALUES ($day, $amount)
            ON CONFLICT (day) DO UPDATE SET millilitres = excluded.millilitres;
            """;
        command.Parameters.AddWithValue("$amount", change.IncomingMillilitres);
        command.ExecuteNonQuery();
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
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var before = CurrentPlan(db, transaction);
        WriteNumberSetting(db, transaction, WaterGoalKey, goal);
        RecordPlan(db, transaction, before, TargetChange.Water);
        transaction.Commit();
    }

    internal void SaveWater(WaterEntry entry)
    {
        if (entry.IsDailyTotal)
        {
            if (!WaterDiaryTransfer.IsValidTotal(entry.Millilitres) || entry.Id != 0)
                throw new ArgumentOutOfRangeException(nameof(entry));
            EditWaterTransferTotal(entry.Day, entry.Millilitres);
            return;
        }

        if (!WaterEntry.IsValidAmount(entry.Millilitres) || entry.MinuteAdded is < 0 or >= 1440 || entry.Id < 0)
            throw new ArgumentOutOfRangeException(nameof(entry));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = entry.Id == 0
            ? $"INSERT INTO {WaterTable} (day, millilitres, minute_added) VALUES ($day, $amount, $minute);"
            : $"UPDATE {WaterTable} SET millilitres = $amount WHERE id = $id AND day = $day;";
        if (entry.Id == 0)
            command.Parameters.AddWithValue("$minute", entry.MinuteAdded!.Value);
        else
            command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        command.Parameters.AddWithValue("$amount", entry.Millilitres);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This water entry is no longer available.");
        ValidateWaterTotal(db, transaction, entry.Day);
        transaction.Commit();
    }

    internal void DeleteWater(WaterEntry entry)
    {
        if (entry.IsDailyTotal)
        {
            EditWaterTransferTotal(entry.Day, 0);
            return;
        }
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {WaterTable} WHERE id = $id AND day = $day;";
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$day", DayKey(entry.Day));
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This water entry is no longer available.");
        // Keep an explicit zero available for exchange if the last log for the day was removed.
        command.CommandText = $"INSERT INTO {WaterTransferTable} (day, millilitres) VALUES ($day, 0) ON CONFLICT (day) DO NOTHING;";
        command.Parameters.RemoveAt("$id");
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private void EditWaterTransferTotal(DateOnly day, long millilitres)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"UPDATE {WaterTransferTable} SET millilitres = $amount WHERE day = $day AND millilitres > 0;";
        command.Parameters.AddWithValue("$amount", millilitres);
        command.Parameters.AddWithValue("$day", DayKey(day));
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This water entry is no longer available.");
        ValidateWaterTotal(db, transaction, day);
        transaction.Commit();
    }

    private static void ValidateWaterTotal(SqliteConnection db, SqliteTransaction transaction, DateOnly day)
    {
        long amount = ReadWaterTransfer(db, transaction, day, day).Single().Millilitres;
        if (!WaterDiaryTransfer.IsValidTotal(amount))
            throw new InvalidOperationException("The daily water total is too large.");
    }
}
