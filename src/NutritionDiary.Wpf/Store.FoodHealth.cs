using System.Globalization;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record ProblemFood(long Id, string Kind, string Name, Food? Food);

public sealed partial class Store
{
    private const string HealthSnapshotFields = "added_sugars,oxalate,potassium,phosphorus,nutrient_sources";
    private const string HealthSnapshotParams = "$added,$oxalate,$potassium,$phosphorus,$sources";
    private readonly bool hasUsdaNutrientValues;
    private readonly bool hasCatalogNutrientValues;

    private void CreateFoodHealthTables()
    {
        using var transaction = local.BeginTransaction();
        using (var create = Cmd(local, """
            CREATE TABLE IF NOT EXISTS food_health_labels(
                food_id INTEGER NOT NULL, kind TEXT NOT NULL, name TEXT NOT NULL, unit TEXT NOT NULL,
                reference REAL NOT NULL, added_sugars REAL, ingredients TEXT, PRIMARY KEY(food_id,kind)
            );
            """))
        {
            create.Transaction = transaction;
            create.ExecuteNonQuery();
        }

        EnsureColumn("food_triggers", "name", "TEXT");
        EnsureColumn("food_health_labels", "potassium", "REAL");
        EnsureColumn("food_health_labels", "phosphorus", "REAL");
        foreach (var table in new[] { "entries", "saved_meal_items" })
        {
            EnsureColumn(table, "added_sugars", "REAL");
            EnsureColumn(table, "oxalate", "REAL");
            EnsureColumn(table, "potassium", "REAL");
            EnsureColumn(table, "phosphorus", "REAL");
            EnsureColumn(table, "nutrient_sources", "TEXT");
        }
        transaction.Commit();

        void EnsureColumn(string table, string column, string type)
        {
            using var exists = Cmd(local, $"SELECT 1 FROM pragma_table_info('{table}') WHERE name=$name", ("$name", column));
            exists.Transaction = transaction;
            if (exists.ExecuteScalar() is not null) return;
            using var alter = Cmd(local, $"ALTER TABLE {table} ADD COLUMN {column} {type}");
            alter.Transaction = transaction;
            alter.ExecuteNonQuery();
        }
    }

    internal FoodLabel? UserFoodLabel(Food food)
    {
        using var command = Cmd(local, """
            SELECT added_sugars,ingredients,potassium,phosphorus FROM food_health_labels
            WHERE food_id=$id AND kind=$kind AND name=$name AND unit=$unit AND reference=$reference
            """, ("$id", food.Id), ("$kind", food.Kind), ("$name", food.Name), ("$unit", food.Unit), ("$reference", food.Reference));
        using var row = command.ExecuteReader();
        return row.Read() ? new(Amount(row, 0), row.IsDBNull(1) ? null : row.GetString(1))
        { Potassium = Amount(row, 2), Phosphorus = Amount(row, 3) } : null;
    }

    internal FoodHealthFacts HealthFacts(Food food) => FoodHealthFacts.For(food, UserFoodLabel(food), CatalogFoodLabel(food));

    private FoodLabel? CatalogFoodLabel(Food food)
    {
        if (food.Kind == "Custom" || food.Unit is not ("g" or "mL") || food.Reference != 100) return null;
        if (food.FdcId is long fdcId) return food.Unit == "g" ? UsdaFoodLabel(food.Id, fdcId) : null;
        if (!hasCatalogNutrientValues) return null;

        using var command = Cmd(catalog, """
            SELECT added_sugars,potassium,phosphorus,source_title,source_url
            FROM catalog_nutrient_values WHERE food_id=$id
            """, ("$id", food.Id));
        using var row = command.ExecuteReader();
        return row.Read() ? new(Amount(row, 0), null, new(row.GetString(3), row.GetString(4)))
        { Potassium = Amount(row, 1), Phosphorus = Amount(row, 2) } : null;
    }

    private FoodLabel? UsdaFoodLabel(long foodId, long fdcId)
    {
        if (!hasUsdaNutrientValues) return null;
        using var command = Cmd(catalog, "SELECT added_sugars,potassium,phosphorus,published FROM usda_nutrient_values WHERE food_id=$id", ("$id", foodId));
        using var row = command.ExecuteReader();
        if (!row.Read()) return null;
        string id = fdcId.ToString(CultureInfo.InvariantCulture);
        string title = $"USDA FoodData Central · FDC {id}";
        if (!row.IsDBNull(3)) title += $" · Published {row.GetString(3)}";
        return new(Amount(row, 0), null, new(title, $"https://fdc.nal.usda.gov/portal-data/external/{id}"))
        { Potassium = Amount(row, 1), Phosphorus = Amount(row, 2) };
    }

    private static double? Amount(SqliteDataReader row, int index) => row.IsDBNull(index) ? null : row.GetDouble(index);

    private static NutrientSources? ReadNutrientSources(SqliteDataReader row, int index)
    {
        if (row.IsDBNull(index)) return null;
        try { return JsonSerializer.Deserialize<NutrientSources>(row.GetString(index)); }
        catch (JsonException) { return null; }
    }

    private static void AddHealthSnapshot(SqliteCommand command, Nutrients nutrition)
    {
        command.Parameters.AddWithValue("$added", (object?)nutrition.AddedSugars ?? DBNull.Value);
        command.Parameters.AddWithValue("$oxalate", (object?)nutrition.Oxalate ?? DBNull.Value);
        command.Parameters.AddWithValue("$potassium", (object?)nutrition.Potassium ?? DBNull.Value);
        command.Parameters.AddWithValue("$phosphorus", (object?)nutrition.Phosphorus ?? DBNull.Value);
        command.Parameters.AddWithValue("$sources", nutrition.Sources is { } sources ? JsonSerializer.Serialize(sources) : (object)DBNull.Value);
    }

    internal FoodSafetyEvidence FoodSafetyEvidenceFor(Food food, FoodHealthFacts facts)
    {
        string name = food.Name;
        string? category = null;
        if (food.Kind != "Custom" && food.Id < 10_000_000_000)
        {
            // Recovered names retain the original menu path. The legacy category IDs are offsets.
            var parts = name.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length > 1)
            {
                category = parts[^2];
                name = parts[^1];
            }
        }
        else if (food.Kind != "Custom")
        {
            using var query = Cmd(catalog, """
                SELECT category.label FROM foods food JOIN catalog_tree category
                ON category.library='food' AND category.node_id=food.category_id AND category.item_id IS NULL
                WHERE food.id=$id AND food.kind=$kind AND food.name=$name
                """, ("$id", food.Id), ("$kind", food.Kind), ("$name", food.Name));
            category = query.ExecuteScalar() as string;
            if (food.Kind == "Branded") name = name[(name.IndexOf(':') + 1)..].Trim();
        }
        return new(name, food.Source, category, food.MarketCountry, food.Published, facts.Evidence)
        {
            AddedSugars = facts.Nutrition.AddedSugars,
            IsGeneric = food.Kind == "Generic"
        };
    }

    internal IReadOnlyDictionary<DateOnly, HealthDiaryDay> ReadHealthDiary(ReportRange range)
    {
        using var transaction = local.BeginTransaction(deferred: true);
        var days = new Dictionary<DateOnly, HealthDiaryDay>();
        Read($"""
            SELECT e.day,{Fields},e.food_id,e.food_kind,t.food_id,{HealthSnapshotFields},e.name,e.meal
            FROM entries e LEFT JOIN food_triggers t ON e.food_id=t.food_id AND e.food_kind=t.kind
            WHERE e.day BETWEEN $start AND $end
            ORDER BY e.day,e.id
            """, (day, row) => day.Foods.Add(new(ReadNutritionSnapshot(row, 1, 14),
                !row.IsDBNull(11) && !row.IsDBNull(12), !row.IsDBNull(13))
                { Name = row.GetString(19), Meal = row.GetString(20) }));
        Read("SELECT day,water FROM daily WHERE day BETWEEN $start AND $end", (day, row) => day.Water = row.GetInt32(1));
        Read(ReadCheckIns + " WHERE c.day BETWEEN $start AND $end", (day, row) => day.CheckIn = ReadCheckIn(row));
        transaction.Commit();
        return days;

        void Read(string sql, Action<HealthDiaryDay, SqliteDataReader> consume)
        {
            using var command = Cmd(local, sql, ("$start", ReportRange.Key(range.Start)), ("$end", ReportRange.Key(range.End)));
            command.Transaction = transaction;
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                var date = DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!days.TryGetValue(date, out var day)) days.Add(date, day = new());
                consume(day, rows);
            }
        }
    }

    internal void SaveFoodLabel(Food food, double? addedSugars, string? ingredients, double? potassium = null, double? phosphorus = null)
    {
        if (new[] { addedSugars, potassium, phosphorus }.Any(amount => amount is double value && (!double.IsFinite(value) || value < 0)))
            throw new ArgumentException("Enter valid nonnegative nutrient amounts or leave the fields blank.");
        ingredients = string.IsNullOrWhiteSpace(ingredients) ? null : ingredients.Trim();
        if (ingredients?.StartsWith("Ingredients:", StringComparison.OrdinalIgnoreCase) == true)
            ingredients = ingredients["Ingredients:".Length..].Trim();
        if (ingredients?.Length == 0) ingredients = null;
        if (ingredients is not null && ingredients.Length > 4000)
            throw new ArgumentException("Enter an ingredient list of 4,000 characters or fewer.");

        if (addedSugars is null && potassium is null && phosphorus is null && ingredients is null)
        {
            Execute(local, "DELETE FROM food_health_labels WHERE food_id=$id AND kind=$kind", ("$id", food.Id), ("$kind", food.Kind));
            return;
        }
        Execute(local, """
            INSERT INTO food_health_labels(food_id,kind,name,unit,reference,added_sugars,ingredients,potassium,phosphorus)
            VALUES($id,$kind,$name,$unit,$reference,$added,$ingredients,$potassium,$phosphorus)
            ON CONFLICT(food_id,kind) DO UPDATE SET name=excluded.name,unit=excluded.unit,reference=excluded.reference,
                added_sugars=excluded.added_sugars,ingredients=excluded.ingredients,
                potassium=excluded.potassium,phosphorus=excluded.phosphorus
            """, ("$id", food.Id), ("$kind", food.Kind), ("$name", food.Name), ("$unit", food.Unit), ("$reference", food.Reference),
            ("$added", addedSugars), ("$ingredients", ingredients), ("$potassium", potassium), ("$phosphorus", phosphorus));
    }

    internal IReadOnlyList<ProblemFood> ProblemFoods()
    {
        var marks = new List<(long Id, string Kind, string? Name)>();
        using (var command = Cmd(local, "SELECT food_id,kind,name FROM food_triggers"))
        using (var row = command.ExecuteReader())
            while (row.Read()) marks.Add((row.GetInt64(0), row.GetString(1), row.IsDBNull(2) ? null : row.GetString(2)));

        return marks.Select(mark =>
        {
            var food = FoodByIdentity(mark.Id, mark.Kind);
            return new ProblemFood(mark.Id, mark.Kind, food?.Name ?? mark.Name ?? $"Unavailable food ({mark.Id})", food);
        }).OrderBy(mark => mark.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private Food? FoodByIdentity(long id, string kind)
    {
        if (kind != "Custom")
        {
            var food = CatalogFood(id);
            return food?.Kind == kind ? food : null;
        }

        using var command = Cmd(local, $"SELECT id,name,'Custom',unit,1,{Fields} FROM custom_foods WHERE id=$id", ("$id", id));
        using var r = command.ExecuteReader();
        return r.Read() ? new Food(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDouble(4), ReadNutrition(r, 5)) : null;
    }

    internal void RemoveProblemFood(long id, string kind) => Execute(local,
        "DELETE FROM food_triggers WHERE food_id=$id AND kind=$kind", ("$id", id), ("$kind", kind));
}
