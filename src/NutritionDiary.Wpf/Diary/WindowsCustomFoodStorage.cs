using System.Globalization;
using System.IO;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal static class WindowsCustomFoodStorage
{
    internal const string NutritionDefinitions = "calories REAL,carbs REAL,fat REAL,protein REAL,fiber REAL,satfat REAL,cholesterol REAL,sodium REAL,sugar REAL,calcium REAL";
    internal const string FoodColumns = "id,name,'Custom',unit,1," + Fields + "," + HealthSnapshotFields;

    internal static void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS custom_foods(id INTEGER PRIMARY KEY,name TEXT NOT NULL,unit TEXT NOT NULL,{NutritionDefinitions});
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT name FROM pragma_table_info('custom_foods');";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) columns.Add(rows.GetString(0));
        foreach (var (name, type) in new (string, string)[]
        {
            ("added_sugars", "REAL"), ("oxalate", "REAL"), ("potassium", "REAL"), ("phosphorus", "REAL"),
            ("nutrient_sources", "TEXT"), ("additional_nutrients", "TEXT"),
            ("transfer_id", "TEXT"), ("transfer_revision", "TEXT"), ("transfer_snapshot", "TEXT")
        })
        {
            if (columns.Contains(name)) continue;
            command.CommandText = $"ALTER TABLE custom_foods ADD COLUMN {name} {type};";
            command.ExecuteNonQuery();
        }
        CustomFoodSyncStorage.EnsureSharedSchema(command);
    }

    internal static Food ReadFood(SqliteDataReader row) =>
        new(row.GetInt64(0), row.GetString(1), "Custom", row.GetString(3), 1, ReadNutritionSnapshot(row, 5, 15));

    internal static LocalCustomFood[] ReadForTransfer(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        bool hasLabels = HasTable(transaction, "food_health_labels");
        string columns = string.Join(",", Fields.Split(',').Select(field => "f." + field));
        string additional = hasLabels
            ? "COALESCE(l.added_sugars,f.added_sugars),f.oxalate,COALESCE(l.potassium,f.potassium),COALESCE(l.phosphorus,f.phosphorus),f.nutrient_sources,f.additional_nutrients"
            : HealthSnapshotFields;
        string labels = hasLabels ? """
            LEFT JOIN food_health_labels l ON l.food_id=f.id AND l.kind='Custom' AND l.name=f.name AND l.unit=f.unit AND l.reference=1
            """ : "";
        command.CommandText = $"""
            SELECT f.id,f.name,'Custom',f.unit,1,{columns},{additional},{CustomFoodSyncStorage.MetadataColumns}
            FROM custom_foods f {labels} ORDER BY f.name COLLATE NOCASE, f.id;
            """;
        using var rows = command.ExecuteReader();
        var foods = new List<LocalCustomFood>();
        while (rows.Read())
        {
            var food = ReadFood(rows);
            foods.Add(new(food.Id.ToString(CultureInfo.InvariantCulture), new(food.Name, food.Unit, AndroidDiaryImport.Snapshot(food.Nutrition)),
                CustomFoodSyncStorage.ReadIdentity(rows, 21)));
        }
        return foods.ToArray();
    }

    internal static CustomFoodImportPlan Plan(SqliteTransaction transaction, IReadOnlyList<CustomFoodTransfer> incoming) =>
        incoming.Count == 0 ? CustomFoodImportPlan.Empty : CustomFoodSyncStorage.Plan(transaction, ReadForTransfer(transaction), incoming);

    internal static string WriteTransfer(SqliteTransaction transaction, CustomFoodChange change)
    {
        var food = change.Incoming.Food;
        var nutrients = AndroidDiaryImport.FromTransferNutrition(food.Nutrition);
        using var write = transaction.Connection!.CreateCommand();
        write.Transaction = transaction;
        write.Parameters.AddWithValue("$name", food.Name);
        write.Parameters.AddWithValue("$unit", food.Serving);
        AddNutrition(write, nutrients);
        AddHealthSnapshot(write, nutrients);
        if (change.LocalKey is string localId)
        {
            string assignments = string.Join(",", Fields.Split(',').Select((field, index) => $"{field}=$n{index}"));
            write.CommandText = $"""
                UPDATE custom_foods SET name=$name,unit=$unit,{assignments},added_sugars=$added,oxalate=$oxalate,
                    potassium=$potassium,phosphorus=$phosphorus,nutrient_sources=$sources,additional_nutrients=$additional
                WHERE id=$id RETURNING id;
                """;
            write.Parameters.AddWithValue("$id", localId);
        }
        else
        {
            write.CommandText = $"""
                INSERT INTO custom_foods(name,unit,{Fields},{HealthSnapshotFields})
                VALUES($name,$unit,{Params},{HealthSnapshotParams}) RETURNING id;
                """;
        }
        if (write.ExecuteScalar() is not long id)
            throw new InvalidDataException("This custom food is no longer available.");
        if (change.LocalKey is not null)
        {
            RefreshRecentName(transaction, id, food.Name);
            UpdateMatchingLabel(transaction, id, food);
        }
        return id.ToString(CultureInfo.InvariantCulture);
    }

    internal static void RefreshRecentName(SqliteTransaction transaction, long id, string name)
    {
        using var update = transaction.Connection!.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE recent_foods SET name=$name WHERE food_id=$id AND kind='Custom';";
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$name", name);
        update.ExecuteNonQuery();
    }

    private static void UpdateMatchingLabel(SqliteTransaction transaction, long id, CustomFoodSnapshot food)
    {
        if (!HasTable(transaction, "food_health_labels")) return;
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        // A label with the same serving supplies the visible nutrient amounts; keep its ingredient text.
        command.CommandText = """
            UPDATE food_health_labels SET added_sugars=$sugars,potassium=$potassium,phosphorus=$phosphorus
            WHERE food_id=$id AND kind='Custom' AND name=$name AND unit=$unit AND reference=1;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", food.Name);
        command.Parameters.AddWithValue("$unit", food.Serving);
        command.Parameters.AddWithValue("$sugars", (object?)food.Nutrition.AddedSugars ?? DBNull.Value);
        command.Parameters.AddWithValue("$potassium", (object?)food.Nutrition.Potassium ?? DBNull.Value);
        command.Parameters.AddWithValue("$phosphorus", (object?)food.Nutrition.Phosphorus ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static bool HasTable(SqliteTransaction transaction, string name)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is not null;
    }
}
