using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record SavedMeal(long Id, string Name, string SourceMeal, int FoodCount)
{
    internal const int MaxNameLength = 80;

    public string FoodCountText => FoodCount == 1 ? "1 food" : $"{FoodCount:N0} foods";
}

internal sealed record MealEdit(long Id, string Name, string SourceMeal, string Signature)
{
    internal static MealEdit Capture(SavedMeal saved, IEnumerable<ScanPortion> portions)
    {
        var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(portions.Select(PendingLabel.From).ToArray(),
            DiaryJsonContext.Default.PendingLabelArray);
        return new(saved.Id, saved.Name, saved.SourceMeal, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)));
    }
}

internal sealed partial class DiaryStore
{
    private static void CreateSavedMealTables(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE saved_meals (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                source_meal TEXT NOT NULL
            );
            CREATE TABLE saved_meal_items (
                meal_id INTEGER NOT NULL REFERENCES saved_meals(id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                name TEXT NOT NULL,
                grams REAL,
                food_id INTEGER,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                serving TEXT,
                quantity REAL,
                nutrition_details TEXT,
                PRIMARY KEY (meal_id, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<SavedMeal> ReadSavedMeals()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT meals.id, meals.name, meals.source_meal, COUNT(*)
            FROM saved_meals AS meals JOIN saved_meal_items AS items ON items.meal_id = meals.id
            GROUP BY meals.id, meals.name, meals.source_meal
            ORDER BY meals.name, meals.id;
            """;
        using var rows = command.ExecuteReader();
        var meals = new List<SavedMeal>();
        while (rows.Read())
            meals.Add(new SavedMeal(rows.GetInt64(0), rows.GetString(1), rows.GetString(2), rows.GetInt32(3)));
        return meals;
    }

    private static long InsertSavedMeal(SqliteConnection db, SqliteTransaction transaction, string meal, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > SavedMeal.MaxNameLength)
            throw new ArgumentException($"Enter a meal name of 1 to {SavedMeal.MaxNameLength} characters.", nameof(name));

        using var add = db.CreateCommand();
        add.Transaction = transaction;
        add.CommandText = """
            INSERT INTO saved_meals (name, source_meal) VALUES ($name, $meal)
            ON CONFLICT (name) DO NOTHING RETURNING id;
            """;
        add.Parameters.AddWithValue("$name", name);
        add.Parameters.AddWithValue("$meal", meal);
        if (add.ExecuteScalar() is not long id)
            throw new InvalidOperationException("A saved meal already has that name.");
        return id;
    }

    internal ScanPortion[] SavedPortions(SavedMeal saved, DateOnly day)
    {
        var portions = AsPortions(ReadSavedMealEntries(saved, day));
        if (portions.Length == 0) throw new InvalidDataException("The saved meal was removed.");
        return portions;
    }

    private static ScanPortion[] AsPortions(IEnumerable<DiaryEntry> entries) =>
        entries.Select(e => new ScanPortion(ScanPortion.Ingredient(e))).ToArray();

    internal void SaveScannedMeal(ScanReview review, string name, MealEdit? editing = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var snapshot = db.CreateCommand();
        snapshot.Transaction = transaction;
        if (review.Entries.Length == 0 || !FinishScanList(snapshot, review))
            throw new InvalidDataException("This scan list changed. Reopen barcode lookup.");
        long id;
        if (editing == null)
            id = InsertSavedMeal(db, transaction, review.Meal, name);
        else
        {
            name = name.Trim();
            if (name.Length is < 1 or > SavedMeal.MaxNameLength) throw new InvalidOperationException("Enter a valid meal name.");
            id = editing.Id;
            var items = AsPortions(ReadSavedMealEntries(db, transaction, id, review.Meal, review.Day));
            var original = new SavedMeal(id, editing.Name, editing.SourceMeal, items.Length);
            if (MealEdit.Capture(original, items) != editing)
                throw new InvalidOperationException("The original meal changed. Save a copy instead.");
            snapshot.CommandText = """
                UPDATE OR IGNORE saved_meals SET name=$name,source_meal=$meal
                WHERE id=$id AND name=$old COLLATE BINARY AND source_meal=$source;
                """;
            snapshot.Parameters.AddWithValue("$id", id);
            snapshot.Parameters.AddWithValue("$name", name);
            snapshot.Parameters.AddWithValue("$old", editing.Name);
            snapshot.Parameters.AddWithValue("$source", editing.SourceMeal);
            snapshot.Parameters.AddWithValue("$meal", review.Meal);
            if (snapshot.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("That name is in use or the original meal changed. Try saving a copy.");
            snapshot.CommandText = "DELETE FROM saved_meal_items WHERE meal_id=$id;";
            snapshot.ExecuteNonQuery();
        }
        snapshot.CommandText = $"""
            INSERT INTO saved_meal_items (meal_id, position, {FoodColumns})
            VALUES ($id, $position, $name, $grams, $food, $calories, $protein, $carbs, $fat, $serving, $quantity, $details);
            """;
        for (int i = 0; i < review.Entries.Length; i++)
        {
            snapshot.Parameters.Clear();
            snapshot.Parameters.AddWithValue("$id", id);
            snapshot.Parameters.AddWithValue("$position", i + 1);
            BindFood(snapshot, review.Entries[i]);
            snapshot.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    internal void SaveMeal(DateOnly day, string meal, string name)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        long id = InsertSavedMeal(db, transaction, meal, name);

        using var snapshot = db.CreateCommand();
        snapshot.Transaction = transaction;
        snapshot.CommandText = $"""
            INSERT INTO saved_meal_items (meal_id, position, {FoodColumns})
            SELECT $id, id, {FoodColumns} FROM entries WHERE day = $day AND meal = $meal;
            """;
        snapshot.Parameters.AddWithValue("$id", id);
        snapshot.Parameters.AddWithValue("$day", DayKey(day));
        snapshot.Parameters.AddWithValue("$meal", meal);
        if (snapshot.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("There are no foods to save in that meal.");
        transaction.Commit();
    }

    internal IReadOnlyList<DiaryEntry> ReadSavedMealEntries(SavedMeal meal, DateOnly day)
    {
        using var db = Open();
        return ReadSavedMealEntries(db, null, meal.Id, meal.SourceMeal, day);
    }

    private static IReadOnlyList<DiaryEntry> ReadSavedMealEntries(SqliteConnection db, SqliteTransaction? transaction,
        long id, string meal, DateOnly day)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT 0, $day, $meal, {FoodColumns}
            FROM saved_meal_items WHERE meal_id = $id ORDER BY position;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal);
        command.Parameters.AddWithValue("$id", id);
        return ReadEntries(command);
    }

    private static LocalSavedMeal[] ReadSavedMealTransfers(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        string foodColumns = string.Join(", ", FoodColumns.Split(", ").Select(column => "i." + column));
        command.CommandText = $"""
            SELECT m.id, $day, m.source_meal, {foodColumns}, m.name, m.transfer_id, m.transfer_revision, m.transfer_snapshot, i.position
            FROM saved_meals m LEFT JOIN saved_meal_items i ON i.meal_id = m.id
            ORDER BY m.name COLLATE NOCASE, m.id, i.position;
            """;
        command.Parameters.AddWithValue("$day", DayKey(DateOnly.MinValue));
        using var rows = command.ExecuteReader();
        var meals = new Dictionary<long, (string Name, string Group, LibraryTransferIdentity? Identity, List<SavedMealTransferFood> Foods)>();
        while (rows.Read())
        {
            long id = rows.GetInt64(0);
            if (!meals.TryGetValue(id, out var meal))
            {
                meal = (rows.GetString(13), rows.GetString(2), LibraryTransferRevisions.ReadIdentity(rows, 14), []);
                meals.Add(id, meal);
            }
            if (!rows.IsDBNull(17))
                meal.Foods.Add(SavedMealFood(ReadEntry(rows)));
        }
        return meals.Select(item => new LocalSavedMeal(item.Key,
            new(item.Value.Name, item.Value.Group, item.Value.Foods.ToArray()), item.Value.Identity)).ToArray();
    }

    private static SavedMealTransferFood SavedMealFood(DiaryEntry entry)
    {
        var (serving, quantity) = TransferPortion(entry);
        return SavedMealTransferFood.Create(entry.Name, serving, quantity, TransferNutrition(entry.Nutrition), entry.Nutrition.Details.Oxalate);
    }

    private static SavedMealImportPlan PlanSavedMeals(SqliteTransaction transaction, IReadOnlyList<SavedMealTransfer> incoming) =>
        incoming.Count == 0 ? SavedMealImportPlan.Empty : SavedMealSyncStorage.Plan(transaction, ReadSavedMealTransfers(transaction), incoming);

    private static long WriteTransferredSavedMeal(SqliteTransaction transaction, SavedMealChange change)
    {
        var meal = change.Incoming.Meal;
        var db = transaction.Connection!;
        using var header = db.CreateCommand();
        header.Transaction = transaction;
        header.CommandText = change.LocalId.HasValue
            ? "UPDATE saved_meals SET name=$name, source_meal=$meal WHERE id=$id RETURNING id;"
            : "INSERT INTO saved_meals (name, source_meal) VALUES ($name, $meal) RETURNING id;";
        header.Parameters.AddWithValue("$name", change.DestinationName);
        header.Parameters.AddWithValue("$meal", meal.SourceMeal);
        if (change.LocalId is long existing)
            header.Parameters.AddWithValue("$id", existing);
        if (header.ExecuteScalar() is not long id)
            throw new InvalidDataException("This saved meal is no longer available.");

        if (change.Local?.Foods.SequenceEqual(meal.Foods) == true)
            return id;

        var previous = new Dictionary<SavedMealTransferFood, Queue<DiaryEntry>>();
        if (change.LocalId.HasValue)
        {
            previous = ReadSavedMealEntries(db, transaction, id, meal.SourceMeal, DateOnly.MinValue).GroupBy(SavedMealFood)
                .ToDictionary(group => group.Key, group => new Queue<DiaryEntry>(group));
            using var remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM saved_meal_items WHERE meal_id=$id;";
            remove.Parameters.AddWithValue("$id", id);
            remove.ExecuteNonQuery();
        }

        using var insert = db.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = $"""
            INSERT INTO saved_meal_items (meal_id, position, {FoodColumns})
            VALUES ($id, $position, $name, $grams, $food, $calories, $protein, $carbs, $fat, $serving, $quantity, $details);
            """;
        for (int position = 0; position < meal.Foods.Length; position++)
        {
            var food = meal.Foods[position];
            var entry = previous.TryGetValue(food, out var matches) && matches.TryDequeue(out var local)
                ? local : ToSavedMealEntry(food, meal.SourceMeal);
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$position", position);
            insert.Parameters.AddWithValue("$name", entry.Name);
            insert.Parameters.AddWithValue("$grams", (object?)entry.Grams ?? DBNull.Value);
            insert.Parameters.AddWithValue("$food", (object?)entry.FoodId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$serving", (object?)entry.Serving ?? DBNull.Value);
            insert.Parameters.AddWithValue("$quantity", (object?)entry.Quantity ?? DBNull.Value);
            BindNutrition(insert, entry.Nutrition);
            insert.ExecuteNonQuery();
        }
        return id;
    }

    private static DiaryEntry ToSavedMealEntry(SavedMealTransferFood food, string meal)
    {
        var nutrition = WindowsBackup.ToNutrition(food.Nutrition);
        bool grams = food.Serving == "g";
        return new(0, DateOnly.MinValue, meal, food.Name, grams ? food.Quantity : null, null,
            nutrition with { Details = nutrition.Details with { Oxalate = food.Oxalate } })
        {
            Serving = grams ? null : food.Serving,
            Quantity = grams ? null : food.Quantity
        };
    }

    internal void AddSavedMeal(long id, DateOnly day, string meal, EntryDestination destination = EntryDestination.Diary)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"""
            INSERT INTO {EntryTable(destination)} (day, meal, {FoodColumns})
            SELECT $day, $meal, {FoodColumns} FROM saved_meal_items WHERE meal_id = $id ORDER BY position;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$meal", meal);
        command.Parameters.AddWithValue("$id", id);
        int added = command.ExecuteNonQuery();
        if (added == 0)
            throw new InvalidOperationException("This saved meal is no longer available.");
        CommitFoodLog(tx, day, destination == EntryDestination.Diary ? added : 0);
    }

    internal void DeleteSavedMeal(long id)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM saved_meals WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }
}
