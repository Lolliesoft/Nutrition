using System.IO;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class DiaryEntryStorage
{
    internal const string Fields = "calories,carbs,fat,protein,fiber,satfat,cholesterol,sodium,sugar,calcium";
    internal const string Params = "$n0,$n1,$n2,$n3,$n4,$n5,$n6,$n7,$n8,$n9";
    internal const string HealthSnapshotFields = "added_sugars,oxalate,potassium,phosphorus,nutrient_sources,additional_nutrients";
    internal const string HealthSnapshotParams = "$added,$oxalate,$potassium,$phosphorus,$sources,$additional";
    internal const string EntryColumns = "day,meal,name,serving,quantity," + Fields + ",food_id,food_kind," + HealthSnapshotFields;
    internal const string EntryFields = "id," + EntryColumns;

    internal static Nutrients ReadNutrition(SqliteDataReader row, int start) =>
        Nutrients.From(Enumerable.Range(start, 10).Select(i => Amount(row, i)).ToArray());

    internal static Nutrients ReadNutritionSnapshot(SqliteDataReader row, int start, int healthStart) => ReadNutrition(row, start) with
    {
        AddedSugars = Amount(row, healthStart),
        Oxalate = Amount(row, healthStart + 1),
        Potassium = Amount(row, healthStart + 2),
        Phosphorus = Amount(row, healthStart + 3),
        Sources = ReadJson<NutrientSources>(row, healthStart + 4),
        Additional = ReadJson<AdditionalDiaryNutrients>(row, healthStart + 5)
    };

    internal static DiaryEntry ReadEntry(SqliteDataReader row) =>
        new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4), row.GetDouble(5),
            ReadNutritionSnapshot(row, 6, 18))
        {
            FoodId = row.IsDBNull(16) ? null : row.GetInt64(16),
            FoodKind = row.IsDBNull(17) ? null : row.GetString(17)
        };

    private static T? ReadJson<T>(SqliteDataReader row, int index)
    {
        if (row.IsDBNull(index)) return default;
        try { return JsonSerializer.Deserialize<T>(row.GetString(index)); }
        catch (JsonException) { return default; }
    }

    private static double? Amount(SqliteDataReader row, int index) => row.IsDBNull(index) ? null : row.GetDouble(index);

    internal static void AddNutrition(SqliteCommand command, Nutrients nutrition)
    {
        var values = nutrition.Values();
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("$n" + i, (object?)values[i] ?? DBNull.Value);
    }

    internal static void AddHealthSnapshot(SqliteCommand command, Nutrients nutrition)
    {
        command.Parameters.AddWithValue("$added", (object?)nutrition.AddedSugars ?? DBNull.Value);
        command.Parameters.AddWithValue("$oxalate", (object?)nutrition.Oxalate ?? DBNull.Value);
        command.Parameters.AddWithValue("$potassium", (object?)nutrition.Potassium ?? DBNull.Value);
        command.Parameters.AddWithValue("$phosphorus", (object?)nutrition.Phosphorus ?? DBNull.Value);
        command.Parameters.AddWithValue("$sources", nutrition.Sources is { } sources ? JsonSerializer.Serialize(sources) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$additional", nutrition.Additional == default
            ? (object)DBNull.Value : JsonSerializer.Serialize(nutrition.Additional));
    }

    internal static long InsertEntry(SqliteTransaction transaction, DiaryEntry entry, string table = "entries")
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO {table}({EntryColumns}) VALUES($d,$m,$name,$s,$q,{Params},$fid,$kind,{HealthSnapshotParams}) RETURNING id;
            """;
        BindEntry(command, entry);
        return (long)command.ExecuteScalar()!;
    }

    internal static void UpdateDiaryEntry(SqliteTransaction transaction, DiaryEntry entry)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE entries SET day=$d,meal=$m,name=$name,serving=$s,quantity=$q,food_id=$fid,food_kind=$kind,
                calories=$n0,carbs=$n1,fat=$n2,protein=$n3,fiber=$n4,satfat=$n5,cholesterol=$n6,sodium=$n7,sugar=$n8,calcium=$n9,
                added_sugars=$added,oxalate=$oxalate,potassium=$potassium,phosphorus=$phosphorus,
                nutrient_sources=$sources,additional_nutrients=$additional
            WHERE id=$id;
            """;
        BindEntry(command, entry);
        command.Parameters.AddWithValue("$id", entry.Id);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("The selected Windows diary entry could not be updated.");
    }

    private static void BindEntry(SqliteCommand command, DiaryEntry entry)
    {
        command.Parameters.AddWithValue("$d", entry.Date);
        command.Parameters.AddWithValue("$m", entry.Meal);
        command.Parameters.AddWithValue("$name", entry.Name);
        command.Parameters.AddWithValue("$s", entry.Serving);
        command.Parameters.AddWithValue("$q", entry.Quantity);
        command.Parameters.AddWithValue("$fid", (object?)entry.FoodId ?? DBNull.Value);
        command.Parameters.AddWithValue("$kind", (object?)entry.FoodKind ?? DBNull.Value);
        AddNutrition(command, entry.Nutrition);
        AddHealthSnapshot(command, entry.Nutrition);
    }
}
