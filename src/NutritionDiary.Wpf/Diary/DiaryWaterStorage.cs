using System.Globalization;
using System.IO;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class DiaryWaterStorage
{
    private const int CupSize = WaterDiaryTransfer.MillilitresPerCup;
    private const string Source = "daily AS cups LEFT JOIN daily_water_remainders AS remainder ON remainder.day = cups.day";
    private static readonly string Millilitres = $"cups.water * {CupSize} + COALESCE(remainder.millilitres, 0)";

    internal static void EnsureTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS daily(day TEXT PRIMARY KEY, water INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS daily_water_remainders (
                day TEXT NOT NULL PRIMARY KEY REFERENCES daily(day) ON DELETE CASCADE,
                millilitres INTEGER NOT NULL CHECK (typeof(millilitres) = 'integer' AND millilitres BETWEEN 0 AND {CupSize - 1})
            );
            """;
        command.ExecuteNonQuery();
    }

    internal static long ReadDay(SqliteConnection db, SqliteTransaction? transaction, string day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {Millilitres} FROM {Source} WHERE cups.day = $day;";
        command.Parameters.AddWithValue("$day", day);
        return command.ExecuteScalar() is long amount ? amount : 0;
    }

    internal static DiaryTransferWater[] ReadRange(SqliteTransaction transaction, DateOnly start, DateOnly end)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT cups.day, {Millilitres} FROM {Source} WHERE cups.day BETWEEN $first AND $last ORDER BY cups.day;";
        command.Parameters.AddWithValue("$first", ReportRange.Key(start));
        command.Parameters.AddWithValue("$last", ReportRange.Key(end));
        using var rows = command.ExecuteReader();
        var water = new List<DiaryTransferWater>();
        while (rows.Read())
        {
            if (!DateOnly.TryParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out var day) || !WaterDiaryTransfer.IsValidTotal(rows.GetInt64(1)))
                throw new InvalidDataException("The diary contains an unreadable water total.");
            water.Add(new(day, rows.GetInt64(1)));
        }
        return water.ToArray();
    }

    internal static void WriteDay(SqliteTransaction transaction, string day, long amount)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO daily (day, water) VALUES ($day, $cups)
            ON CONFLICT (day) DO UPDATE SET water = excluded.water;
            INSERT INTO daily_water_remainders (day, millilitres) VALUES ($day, $remainder)
            ON CONFLICT (day) DO UPDATE SET millilitres = excluded.millilitres;
            """;
        command.Parameters.AddWithValue("$day", day);
        command.Parameters.AddWithValue("$cups", amount / CupSize);
        command.Parameters.AddWithValue("$remainder", amount % CupSize);
        command.ExecuteNonQuery();
    }

    internal static string ReportSource(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM pragma_table_info('daily_water_remainders') WHERE name = 'millilitres';";
        return command.ExecuteScalar() is null ? "daily"
            : $"(SELECT cups.day, CAST({Millilitres} AS REAL) / {CupSize} AS water FROM {Source})";
    }

    internal static string Format(long millilitres)
    {
        double cups = WaterDiaryTransfer.Cups(millilitres);
        return $"{millilitres:N0} mL ({cups:0.###} {(cups == 1 ? "cup" : "cups")})";
    }
}
