using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string PantryCookTable = "pantry_last_cook";
    private const string CookFields = ", remaining, cook_id, recipe_name, servings, day";
    private const string PantryCookColumns = PantryColumns + CookFields;

    private static void CreatePantryCookTable(SqliteCommand command)
    {
        // One before/after snapshot per affected batch. The next cook replaces this set.
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS pantry_last_cook (
                id TEXT PRIMARY KEY NOT NULL,
                name TEXT NOT NULL,
                amount REAL NOT NULL,
                unit TEXT NOT NULL,
                location INTEGER NOT NULL,
                low_at REAL,
                best_before TEXT,
                remaining REAL NOT NULL CHECK(remaining >= 0 AND remaining < amount),
                cook_id TEXT NOT NULL,
                recipe_name TEXT NOT NULL,
                servings REAL NOT NULL CHECK(servings > 0),
                day TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    internal (IReadOnlyList<PantryItem> Items, PantryCookReceipt? LastCook) ReadPantryWithLastCook()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return (ReadPantry(command), ReadLastCook(command));
    }

    private static PantryCookReceipt? ReadLastCook(SqliteCommand command, bool includeLeftovers = true, bool includePlans = true, bool barcodes = true)
    {
        var columns = barcodes ? PantryCookColumns : LegacyPantryColumns + ", NULL" + CookFields;
        command.CommandText = $"SELECT {columns} FROM main.{PantryCookTable} ORDER BY name COLLATE NOCASE, best_before, id;";
        using var reader = command.ExecuteReader();
        var uses = new List<PantryUse>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        (string Id, string Name, double Servings, DateOnly Day)? header = null;
        while (reader.Read())
        {
            var item = ReadPantryItem(reader);
            if (!ids.Add(item.Id) || reader.GetValue(8) is not (long or double)
                || reader.GetValue(9) is not string id || !Guid.TryParseExact(id, "N", out _)
                || reader.GetValue(10) is not string name || string.IsNullOrWhiteSpace(name) || name.Length > Recipe.MaxNameLength
                || reader.GetValue(11) is not (double or long) || ServingMeasurements.PositiveAmount(reader.GetDouble(11)) is not double servings
                || reader.GetValue(12) is not string day)
                throw new InvalidDataException("The pantry contains an unreadable cooking record.");
            double remaining = reader.GetDouble(8);
            var date = ReadDayKey(day);
            header ??= (id, name, servings, date);
            if (header.Value != (id, name, servings, date) || item.BestBefore < date
                || !double.IsFinite(remaining) || remaining < 0 || remaining >= item.Amount)
                throw new InvalidDataException("The last cook contains inconsistent pantry amounts or dates.");
            uses.Add(new(item, remaining));
        }
        if (header is not { } row)
            return null;
        reader.Close();
        var batch = includeLeftovers ? ReadLeftovers(command, row.Id, includePlans).SingleOrDefault() : null;
        if (batch is not null && (batch.Name != row.Name || batch.Cooked != row.Day
            || batch.Saved > row.Servings || batch.Remaining != batch.Saved))
            throw new InvalidDataException("The last cook does not match the saved leftovers.");
        return new(row.Id, row.Name, row.Servings, row.Day, uses.ToArray()) { Leftovers = batch };
    }

    internal PantryCookReceipt? TryCookRecipe(PantryCookPreview reviewed, IReadOnlyList<int> selected, DateOnly today,
        LeftoverRequest? keep = null)
    {
        var indices = selected.ToArray();
        if (reviewed.Today != today || (indices.Length == 0 && keep is null) || indices.Distinct().Count() != indices.Length
            || indices.Any(i => i < 0 || i >= reviewed.Ingredients.Length || !reviewed.Ingredients[i].CanUse))
            return null;

        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var recipe = ReadRecipes(command).SingleOrDefault(item => item.Id == reviewed.Recipe.Id);
        if (recipe is null || recipe.ScaleToServings(reviewed.Servings) is null)
            return null;
        var stock = new PantryRecipeIndex(ReadPantry(command), today);
        var fresh = PantryCookPreview.Create(recipe, reviewed.Servings, today, stock);
        if (!reviewed.Matches(fresh))
            return null;

        var uses = indices.SelectMany(i => fresh.Ingredients[i].Uses).ToArray();
        var batch = keep is null ? null : LeftoverBatch.Create(fresh, keep);
        if (keep is not null && (batch is null || !InsertLeftovers(command, batch)))
            return null;
        var receipt = new PantryCookReceipt(batch?.Id ?? Guid.NewGuid().ToString("N"), recipe.Name, fresh.Servings, today, uses)
        {
            Leftovers = batch
        };
        // Saving an already prepared meal without deducting stock leaves the previous undo available.
        if (uses.Length > 0)
        {
            command.Parameters.Clear();
            command.CommandText = $"DELETE FROM {PantryCookTable};";
            command.ExecuteNonQuery();
        }
        foreach (var use in uses)
        {
            command.Parameters.Clear();
            command.CommandText = $"""
                INSERT INTO {PantryCookTable} ({PantryCookColumns})
                SELECT {PantryColumns}, $remaining, $cook, $recipe, $servings, $day
                FROM {PantryTable} WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$remaining", use.Remaining);
            command.Parameters.AddWithValue("$cook", receipt.Id);
            command.Parameters.AddWithValue("$recipe", receipt.RecipeName);
            command.Parameters.AddWithValue("$servings", receipt.Servings);
            command.Parameters.AddWithValue("$day", DayKey(today));
            command.Parameters.AddWithValue("$id", use.Before.Id);
            if (command.ExecuteNonQuery() != 1 || !ChangeStock(command, use.Before, use.Remaining))
                return null;
        }
        transaction.Commit();
        return receipt;
    }

    internal bool TryUndoCook(PantryCookReceipt reviewed)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var current = ReadLastCook(command);
        if (current is null || current.UndoBlocked || current.Id != reviewed.Id || current.RecipeName != reviewed.RecipeName
            || current.Day != reviewed.Day || current.Servings != reviewed.Servings || current.Leftovers != reviewed.Leftovers
            || !current.Uses.OrderBy(use => use.Before.Id).SequenceEqual(reviewed.Uses.OrderBy(use => use.Before.Id))
            || !current.MatchesStock(ReadPantry(command)))
            return false;
        if (current.Leftovers is not null && !RemoveLeftovers(command, current.Id))
            return false;
        foreach (var use in current.Uses)
            if (!ChangeStock(command, use.After, use.Before.Amount))
                return false;
        command.Parameters.Clear();
        command.CommandText = $"DELETE FROM {PantryCookTable};";
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    private static bool ChangeStock(SqliteCommand command, PantryItem before, double amount)
    {
        command.Parameters.Clear();
        command.CommandText = $"UPDATE {PantryTable} SET amount = $after WHERE id = $id AND amount = $before;";
        command.Parameters.AddWithValue("$id", before.Id);
        command.Parameters.AddWithValue("$before", before.Amount);
        command.Parameters.AddWithValue("$after", amount);
        return command.ExecuteNonQuery() == 1;
    }
}
