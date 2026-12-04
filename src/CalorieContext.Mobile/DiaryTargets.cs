using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal readonly record struct DiaryTargets(double? Calories, double? Protein, double? Carbs, double? Fat)
{
    private const string CaloriesKey = "calorie_target";
    private const string ProteinKey = "protein_target";
    private const string CarbsKey = "carb_target";
    private const string FatKey = "fat_target";

    internal bool HasValues => Calories.HasValue || Protein.HasValue || Carbs.HasValue || Fat.HasValue;

    internal bool WouldChange(DiaryTargets current) =>
        (Calories.HasValue && Calories != current.Calories) ||
        (Protein.HasValue && Protein != current.Protein) ||
        (Carbs.HasValue && Carbs != current.Carbs) ||
        (Fat.HasValue && Fat != current.Fat);

    internal static DiaryTargets Read(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT key, value FROM settings
            WHERE key IN ('{CaloriesKey}', '{ProteinKey}', '{CarbsKey}', '{FatKey}')
                AND typeof(value) IN ('integer', 'real');
            """;
        using var rows = command.ExecuteReader();
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        while (rows.Read())
        {
            var value = rows.GetDouble(1);
            if (double.IsFinite(value) && value > 0)
                values[rows.GetString(0)] = value;
        }
        return new(Value(CaloriesKey), Value(ProteinKey), Value(CarbsKey), Value(FatKey));

        double? Value(string key) => values.TryGetValue(key, out var value) ? value : null;
    }

    internal void Save(SqliteConnection db, SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ($key, $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value;
            """;
        var key = command.Parameters.Add("$key", SqliteType.Text);
        var value = command.Parameters.Add("$value", SqliteType.Real);
        Write(CaloriesKey, Calories);
        Write(ProteinKey, Protein);
        Write(CarbsKey, Carbs);
        Write(FatKey, Fat);

        void Write(string targetKey, double? amount)
        {
            if (amount is not double known)
                return;
            key.Value = targetKey;
            value.Value = known;
            command.ExecuteNonQuery();
        }
    }
}
