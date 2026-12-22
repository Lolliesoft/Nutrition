using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string LeftoverTable = "leftovers";
    private const string LeftoverColumns =
        "id, name, cooked, saved, remaining, location, best_before, calories, protein, carbs, fat, nutrition_details";

    private static void CreateLeftoverTable(SqliteCommand command, string table = LeftoverTable)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {table} (
                id TEXT PRIMARY KEY NOT NULL,
                name TEXT NOT NULL,
                cooked TEXT NOT NULL,
                saved REAL NOT NULL CHECK(saved > 0),
                remaining REAL NOT NULL CHECK(remaining > 0 AND remaining <= saved),
                location INTEGER NOT NULL CHECK(location BETWEEN 0 AND 3),
                best_before TEXT,
                calories REAL, protein REAL, carbs REAL, fat REAL, nutrition_details TEXT
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<LeftoverBatch> ReadLeftovers()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return ReadLeftovers(command);
    }

    private static List<LeftoverBatch> ReadLeftovers(SqliteCommand command, string? id = null, bool includePlans = true,
        string table = LeftoverTable)
    {
        command.Parameters.Clear();
        command.CommandText = $"SELECT {LeftoverColumns} FROM main.{table} " +
            (id is null ? "ORDER BY best_before IS NULL, best_before, cooked, name COLLATE NOCASE, id;" : "WHERE id = $id;");
        if (id is not null)
            command.Parameters.AddWithValue("$id", id);

        var result = new List<LeftoverBatch>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetValue(0) is not string key || !ids.Add(key) || reader.GetValue(1) is not string name
                || reader.GetValue(2) is not string day || reader.GetValue(3) is not (double or long)
                || reader.GetValue(4) is not (double or long) || reader.GetValue(5) is not (long and >= 0L and <= 3L)
                || reader.GetValue(6) is not (DBNull or string) || reader.GetValue(11) is not (DBNull or string)
                || Enumerable.Range(7, 4).Any(i => reader.GetValue(i) is not (double or long or DBNull)))
                throw new InvalidDataException("The leftovers contain an unreadable batch.");
            var item = new LeftoverBatch(key, name, ReadDayKey(day), reader.GetDouble(3), reader.GetDouble(4),
                (PantryLocation)reader.GetInt32(5), reader.IsDBNull(6) ? null : ReadDayKey(reader.GetString(6)),
                ReadNutrition(reader, 7, 11));
            if (!item.IsValid)
                throw new InvalidDataException("Check the dates, amounts and nutrition for this leftover batch.");
            result.Add(item);
        }
        reader.Close();
        if (includePlans)
            AttachLeftoverPlans(command, result, id);
        command.Parameters.Clear();
        return result;
    }

    private static bool InsertLeftovers(SqliteCommand command, LeftoverBatch item, string table = LeftoverTable)
    {
        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO {table} ({LeftoverColumns})
            VALUES ($id, $name, $cooked, $saved, $remaining, $location, $date, $calories, $protein, $carbs, $fat, $details)
            ON CONFLICT(id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$name", item.Name);
        command.Parameters.AddWithValue("$cooked", DayKey(item.Cooked));
        command.Parameters.AddWithValue("$saved", item.Saved);
        command.Parameters.AddWithValue("$remaining", item.Remaining);
        BindStorage(command, item);
        BindNutrition(command, item.PerServing);
        return command.ExecuteNonQuery() == 1;
    }

    private static void BindStorage(SqliteCommand command, LeftoverBatch item)
    {
        command.Parameters.AddWithValue("$location", (int)item.Location);
        command.Parameters.AddWithValue("$date", item.BestBefore is DateOnly date ? DayKey(date) : DBNull.Value);
    }

    internal bool TryMoveLeftovers(LeftoverBatch reviewed, PantryLocation location, DateOnly? bestBefore)
    {
        var changed = reviewed with { Location = location, BestBefore = bestBefore };
        if (!changed.IsValid)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (ReadLeftovers(command, reviewed.Id).SingleOrDefault() != reviewed)
            return false;
        command.CommandText = $"UPDATE {LeftoverTable} SET location = $location, best_before = $date WHERE id = $id;";
        command.Parameters.AddWithValue("$id", reviewed.Id);
        BindStorage(command, changed);
        if (command.ExecuteNonQuery() != 1)
            return false;
        transaction.Commit();
        return true;
    }

    private static bool RemoveLeftovers(SqliteCommand command, string id)
    {
        command.Parameters.Clear();
        command.CommandText = $"DELETE FROM {LeftoverTable} WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() == 1;
    }

    // A null destination means used elsewhere or discarded. Never touch the raw ingredients here.
    internal bool TryUseLeftovers(LeftoverBatch reviewed, double amount, PortionUnit unit, (DateOnly Day, string Meal)? log)
    {
        if (log is { } target && string.IsNullOrWhiteSpace(target.Meal))
            return false;

        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var current = ReadLeftovers(command, reviewed.Id).SingleOrDefault();
        if (current is null || current != reviewed || current.FreePortion(amount, unit) is not { } portion)
            return false;

        double remaining = portion.Remaining + current.Reserved;
        if (remaining >= current.Remaining || !ConsumeLeftovers(command, current.Id, remaining))
            return false;
        if (log is { } destination)
            Save(db, transaction, current.ForDiary(portion, destination.Day, destination.Meal), EntryDestination.Diary);
        if (log.HasValue) CommitFoodLog(transaction, log.Value.Day, 1);
        else transaction.Commit();
        return true;
    }

    private static bool ConsumeLeftovers(SqliteCommand command, string id, double remaining)
    {
        command.Parameters.Clear();
        if (remaining == 0)
        {
            if (!RemoveLeftovers(command, id))
                return false;
        }
        else
        {
            command.CommandText = $"UPDATE {LeftoverTable} SET remaining = $amount WHERE id = $id;";
            command.Parameters.AddWithValue("$amount", remaining);
            command.Parameters.AddWithValue("$id", id);
            if (command.ExecuteNonQuery() != 1)
                return false;
        }
        // Undoing a cook after using any of its output would recreate consumed ingredients.
        command.Parameters.Clear();
        command.CommandText = $"DELETE FROM {PantryCookTable} WHERE cook_id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        return true;
    }
}
