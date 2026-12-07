using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal IReadOnlyList<DiaryNutrient> ReadDiaryNutrients()
    {
        using var db = Open();
        return ReadDiaryNutrients(db);
    }

    private static IReadOnlyList<DiaryNutrient> ReadDiaryNutrients(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT value FROM settings WHERE key IN ('diary_nutrient_1', 'diary_nutrient_2', 'diary_nutrient_3') ORDER BY key;
            """;
        using var rows = command.ExecuteReader();
        if (!rows.Read())
            return DiaryNutrient.Optional.Take(3).ToArray();

        var selected = new List<DiaryNutrient>(3);
        do
        {
            double code = rows.GetDouble(0);
            if (DiaryNutrient.Optional.FirstOrDefault(nutrient => nutrient.Id == code) is { } value && !selected.Contains(value))
                selected.Add(value);
        } while (rows.Read());
        return selected;
    }

    internal void SaveDiaryNutrients(IReadOnlyList<DiaryNutrient> selected)
    {
        if (selected.Count > 3 || selected.Distinct().Count() != selected.Count
            || selected.Any(nutrient => !DiaryNutrient.Optional.Contains(nutrient)))
            throw new ArgumentException("Choose up to three different optional nutrients.", nameof(selected));

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO settings (key, value)
            VALUES ('diary_nutrient_1', $first), ('diary_nutrient_2', $second), ('diary_nutrient_3', $third)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$first", selected.ElementAtOrDefault(0)?.Id ?? 0);
        command.Parameters.AddWithValue("$second", selected.ElementAtOrDefault(1)?.Id ?? 0);
        command.Parameters.AddWithValue("$third", selected.ElementAtOrDefault(2)?.Id ?? 0);
        command.ExecuteNonQuery();
    }
}
