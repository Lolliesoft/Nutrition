using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string RecipeTable = "recipes";
    private const string ReferencePrefix = "recipe_source_";
    private const string RecipeColumns = "id, name, servings, cooked_grams";
    private const string IngredientTable = "recipe_ingredients";
    private const string IngredientColumns = "recipe_id, position, name, amount, serving, food_id, calories, protein, carbs, fat, nutrition_details";

    private static void CreateRecipeTables(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {RecipeTable} (
                id TEXT NOT NULL PRIMARY KEY CHECK (length(id) = 32),
                name TEXT NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND {Recipe.MaxNameLength}),
                servings REAL NOT NULL CHECK (servings > 0),
                cooked_grams REAL CHECK (cooked_grams > 0)
            );
            CREATE TABLE {IngredientTable} (
                recipe_id TEXT NOT NULL REFERENCES {RecipeTable}(id) ON DELETE CASCADE,
                position INTEGER NOT NULL CHECK (position >= 0),
                name TEXT NOT NULL CHECK (length(trim(name)) > 0),
                amount REAL NOT NULL CHECK (amount > 0),
                serving TEXT,
                food_id INTEGER,
                calories REAL,
                protein REAL,
                carbs REAL,
                fat REAL,
                nutrition_details TEXT,
                PRIMARY KEY (recipe_id, position)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal IReadOnlyList<Recipe> ReadRecipes()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadRecipes(command);
    }

    // Run only for the recent sort. Diary history is the source of truth, including edits and restores.
    internal Dictionary<string, DateOnly> RecentRecipeDays(DateOnly today)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT r.id, MAX(e.day)
            FROM entries e JOIN recipes r
              ON r.id = CASE WHEN json_valid(e.nutrition_details) THEN json_extract(e.nutrition_details, '$.RecipeId') END
            WHERE e.day <= $today AND e.nutrition_details IS NOT NULL
            GROUP BY r.id;
            """;
        command.Parameters.AddWithValue("$today", DayKey(today));
        using var reader = command.ExecuteReader();
        Dictionary<string, DateOnly> result = [];
        while (reader.Read()) result.Add(reader.GetString(0), ReadDayKey(reader.GetString(1)));
        return result;
    }

    // A plan typically refers to a handful of recipes. Leave the rest of the book
    // (and especially its ingredient snapshots) in SQLite. Keep below SQLite's variable limit.
    private static IReadOnlyList<Recipe> RecipesForGroceries(SqliteCommand command, IReadOnlyList<DiaryEntry> drafts)
    {
        var ids = drafts.Where(d => !d.HasLeftover).Select(d => d.Nutrition.Details.RecipeId)
            .OfType<string>().Distinct(StringComparer.Ordinal);
        return ids.Chunk(400).SelectMany(batch => ReadRecipes(command, batch)).ToArray();
    }

    private static IReadOnlyList<Recipe> ReadRecipes(SqliteCommand parent, params string[] ids)
    {
        using var command = parent.Connection!.CreateCommand();
        command.Transaction = parent.Transaction;
        var keys = ids.Select((_, index) => "$recipe" + index).ToArray();
        for (int i = 0; i < keys.Length; i++) command.Parameters.AddWithValue(keys[i], ids[i]);
        // Read the headers and their snapshots in one statement so edits cannot split the view.
        command.CommandText = $"""
            SELECT r.id, r.name, r.servings, r.cooked_grams,
                   i.name, i.amount, i.serving, i.food_id, i.calories, i.protein, i.carbs, i.fat, i.nutrition_details,
                   s.value, b.value
            FROM main.{RecipeTable} AS r LEFT JOIN main.{IngredientTable} AS i ON i.recipe_id = r.id
            LEFT JOIN main.settings AS s ON s.key = '{ReferencePrefix}' || r.id AND i.position = 0
            LEFT JOIN main.settings AS b ON b.key = '{InfoPrefix}' || r.id AND i.position = 0
            {(keys.Length == 0 ? "" : $"WHERE r.id IN ({string.Join(",", keys)})")}
            ORDER BY r.name COLLATE NOCASE, r.id, i.position;
            """;
        using var rows = command.ExecuteReader();
        var recipes = new List<Recipe>();
        List<RecipeIngredient>? ingredients = null;
        string? previousId = null;
        while (rows.Read())
        {
            string id = rows.GetString(0);
            if (id != previousId)
            {
                previousId = id;
                ingredients = [];
                recipes.Add(new(id, rows.GetString(1), rows.GetDouble(2), Amount(rows, 3), ingredients)
                {
                    Reference = rows.IsDBNull(13) ? null : ReadRecipeReference(rows.GetValue(13)),
                    Info = rows.IsDBNull(14) ? RecipeInfo.Empty : ParseInfo(rows.GetValue(14))
                });
            }
            if (!rows.IsDBNull(4))
            {
                string? serving = rows.IsDBNull(6) ? null : rows.GetString(6);
                var nutrition = ReadNutrition(rows, 8, 12);
                ingredients!.Add(new(rows.GetString(4), rows.GetDouble(5), serving ?? nutrition.Details.RecipeIngredientServing,
                    rows.IsDBNull(7) ? null : rows.GetInt32(7), nutrition with
                    {
                        Details = nutrition.Details with { RecipeIngredientServing = null }
                    })
                {
                    Unit = serving is null ? PortionUnit.Grams : PortionUnit.Servings
                });
            }
        }
        if (recipes.Any(recipe => !recipe.IsValid))
            throw new InvalidDataException("A saved recipe contains unreadable data.");
        return recipes;
    }

    private static RecipeReference ReadRecipeReference(object value)
    {
        try
        {
            if (value is string json && json.Length <= 180000 &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.RecipeReference) is { IsValid: true } reference)
                return reference;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid recipe source.", error); }
        throw new InvalidDataException("Invalid recipe source.");
    }

    internal void SaveRecipe(Recipe recipe, bool editing, RecipeImportDraft? import = null,
        RecipePhoto? photo = null, bool removePhoto = false, ScanReview? scans = null, Recipe? source = null)
    {
        if (!recipe.IsValid)
            throw new ArgumentException("A recipe needs a name, servings greater than zero, and at least one ingredient.", nameof(recipe));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (source != null)
        {
            // Compare ingredient snapshots too. The collection instances differ across reads.
            var current = ReadRecipes(command, source.Id).SingleOrDefault();
            command.Parameters.Clear();
            if (editing != (source.Id == recipe.Id) || current == null
                || (current with { Ingredients = source.Ingredients }) != source
                || !source.Ingredients.SequenceEqual(current.Ingredients))
                throw new InvalidDataException("This recipe has changed. Reopen it before saving.");
            if (!editing && !removePhoto && photo == null)
                photo = ReadRecipePhoto(source.Id, db, transaction);
        }
        if (scans != null && (editing || !FinishScanList(command, scans)))
            throw new InvalidDataException("This scan list changed. Reopen barcode lookup.");
        command.CommandText = editing
            ? $"UPDATE {RecipeTable} SET name = $name, servings = $servings, cooked_grams = $weight WHERE id = $id;"
            : $"INSERT INTO {RecipeTable} ({RecipeColumns}) VALUES ($id, $name, $servings, $weight);";
        command.Parameters.AddWithValue("$id", recipe.Id);
        command.Parameters.AddWithValue("$name", recipe.Name.Trim());
        command.Parameters.AddWithValue("$servings", recipe.Servings);
        command.Parameters.AddWithValue("$weight", (object?)recipe.CookedGrams ?? DBNull.Value);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("This recipe is no longer available.");

        // The settings table travels with Android backups, including older diaries.
        command.Parameters.Clear();
        command.CommandText = "DELETE FROM settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", ReferencePrefix + recipe.Id);
        if (recipe.Reference is { } recipeLink)
        {
            command.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES ($key,$json);";
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(recipeLink, DiaryJsonContext.Default.RecipeReference));
        }
        command.ExecuteNonQuery();

        WriteInfo(db, transaction, recipe.Id, recipe.Info);
        if (photo is not null || removePhoto) WritePhoto(db, transaction, recipe.Id, photo);
        using var ingredient = db.CreateCommand();
        ingredient.Transaction = transaction;
        if (editing)
        {
            ingredient.CommandText = $"DELETE FROM {IngredientTable} WHERE recipe_id = $id;";
            ingredient.Parameters.AddWithValue("$id", recipe.Id);
            ingredient.ExecuteNonQuery();
        }
        ingredient.CommandText = $"""
            INSERT INTO {IngredientTable} ({IngredientColumns})
            VALUES ($id, $position, $name, $amount, $serving, $food, $calories, $protein, $carbs, $fat, $details);
            """;
        for (int position = 0; position < recipe.Ingredients.Count; position++)
        {
            var item = recipe.Ingredients[position];
            ingredient.Parameters.Clear();
            ingredient.Parameters.AddWithValue("$id", recipe.Id);
            ingredient.Parameters.AddWithValue("$position", position);
            ingredient.Parameters.AddWithValue("$name", item.Name);
            ingredient.Parameters.AddWithValue("$amount", item.Amount);
            ingredient.Parameters.AddWithValue("$serving", item.UsesGrams ? DBNull.Value : (object?)item.Serving ?? DBNull.Value);
            ingredient.Parameters.AddWithValue("$food", (object?)item.FoodId ?? DBNull.Value);
            // A null serving column has always marked a gram amount. Keep the label basis in the snapshot.
            BindNutrition(ingredient, item.UsesGrams && item.Serving is string reference
                ? item.Nutrition with { Details = item.Nutrition.Details with { RecipeIngredientServing = reference } }
                : item.Nutrition);
            ingredient.ExecuteNonQuery();
        }
        if (import is not null) FinishImport(db, transaction, import, recipe);
        transaction.Commit();
    }

    internal void DeleteRecipe(Recipe recipe)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        using var transaction = db.BeginTransaction();
        command.Transaction = transaction;
        WritePhoto(db, transaction, recipe.Id, null);
        command.CommandText = $"DELETE FROM {RecipeTable} WHERE id = $id; DELETE FROM settings WHERE key IN ($key,$info);";
        command.Parameters.AddWithValue("$info", InfoPrefix + recipe.Id);
        command.Parameters.AddWithValue("$key", ReferencePrefix + recipe.Id);
        command.Parameters.AddWithValue("$id", recipe.Id);
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
