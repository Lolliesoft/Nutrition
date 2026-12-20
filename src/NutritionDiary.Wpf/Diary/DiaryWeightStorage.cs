using System.Globalization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class DiaryWeightStorage
{
    internal static void EnsureTable(SqliteCommand command)
    {
        // Keep pounds in checkins for the Windows diary and exercise calculations.
        // A companion row retains an imported unit or records an explicit removal.
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS checkins (day TEXT PRIMARY KEY, weight REAL, steps INTEGER, note TEXT NOT NULL DEFAULT '');
            CREATE TABLE IF NOT EXISTS checkin_weight_transfer (
                day TEXT NOT NULL PRIMARY KEY,
                amount REAL,
                unit TEXT,
                CHECK ((amount IS NULL AND unit IS NULL) OR
                    (amount IS NOT NULL AND amount > 0 AND unit IS NOT NULL AND unit IN ('kg', 'lb')))
            );
            CREATE TRIGGER IF NOT EXISTS checkin_weight_transfer_insert AFTER INSERT ON checkins
            WHEN NEW.weight IS NOT NULL BEGIN
                DELETE FROM checkin_weight_transfer WHERE day = NEW.day;
            END;
            CREATE TRIGGER IF NOT EXISTS checkin_weight_transfer_update AFTER UPDATE OF weight ON checkins
            WHEN OLD.weight IS NOT NEW.weight BEGIN
                DELETE FROM checkin_weight_transfer WHERE day = NEW.day;
                INSERT INTO checkin_weight_transfer (day, amount, unit)
                    SELECT NEW.day, NULL, NULL WHERE NEW.weight IS NULL;
            END;
            CREATE TRIGGER IF NOT EXISTS checkin_weight_transfer_delete AFTER DELETE ON checkins
            WHEN OLD.weight IS NOT NULL BEGIN
                INSERT INTO checkin_weight_transfer (day, amount, unit) VALUES (OLD.day, NULL, NULL)
                ON CONFLICT (day) DO UPDATE SET amount = NULL, unit = NULL;
            END;
            """;
        command.ExecuteNonQuery();
    }

    internal static DiaryTransferWeight[] ReadRange(SqliteTransaction transaction, DateOnly start, DateOnly end)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT c.day, c.weight, recorded.amount, recorded.unit
            FROM checkins AS c LEFT JOIN checkin_weight_transfer AS recorded ON recorded.day = c.day
            WHERE c.day BETWEEN $first AND $last AND c.weight IS NOT NULL
            UNION ALL
            SELECT day, NULL, NULL, NULL FROM checkin_weight_transfer
            WHERE day BETWEEN $first AND $last AND amount IS NULL
            ORDER BY 1;
            """;
        command.Parameters.AddWithValue("$first", ReportRange.Key(start));
        command.Parameters.AddWithValue("$last", ReportRange.Key(end));
        using var rows = command.ExecuteReader();
        var weights = new List<DiaryTransferWeight>();
        while (rows.Read())
        {
            var day = DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            DiaryWeight? value = rows.IsDBNull(1) ? null : rows.IsDBNull(2)
                ? new DiaryWeight(rows.GetDouble(1), WeightDiaryTransfer.Pounds)
                : new DiaryWeight(rows.GetDouble(2), rows.GetString(3));
            weights.Add(new(day, value));
        }
        return weights.ToArray();
    }

    internal static void WriteDay(SqliteTransaction transaction, DiaryTransferWeight weight)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$day", ReportRange.Key(weight.Day));
        if (weight.Value is DiaryWeight entry)
        {
            command.CommandText = """
                INSERT INTO checkins (day, weight, note) VALUES ($day, $pounds, '')
                ON CONFLICT (day) DO UPDATE SET weight = excluded.weight;
                """;
            command.Parameters.AddWithValue("$pounds", WeightDiaryTransfer.AmountIn(entry.Amount, entry.Unit, WeightDiaryTransfer.Pounds));
        }
        else
        {
            command.CommandText = "UPDATE checkins SET weight = NULL WHERE day = $day;";
        }
        command.ExecuteNonQuery();

        command.CommandText = """
            INSERT INTO checkin_weight_transfer (day, amount, unit) VALUES ($day, $amount, $unit)
            ON CONFLICT (day) DO UPDATE SET amount = excluded.amount, unit = excluded.unit;
            """;
        command.Parameters.AddWithValue("$amount", (object?)weight.Value?.Amount ?? DBNull.Value);
        command.Parameters.AddWithValue("$unit", (object?)weight.Value?.Unit ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
