using System.Globalization;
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

    internal static string Format(double value, string unit) =>
        value is > 0 and < 0.01 ? $"<{0.01:0.##} {unit}" : $"{value:0.##} {unit}";

    internal static bool TryParseOptional(string? text, double? saved, out double? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (saved is double existing && text.Trim() == existing.ToString(CultureInfo.CurrentCulture))
        {
            target = existing;
            return true;
        }
        if (!Nutrition.TryParseAmount(text, out var amount) || amount <= 0)
            return false;

        target = amount;
        return true;
    }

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

    internal void Save(SqliteConnection db, SqliteTransaction transaction, DiaryTargets? beforeEdit = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ($key, $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value;
            """;
        var key = command.Parameters.Add("$key", SqliteType.Text);
        var value = command.Parameters.Add("$value", SqliteType.Real);
        using var clear = db.CreateCommand();
        clear.Transaction = transaction;
        clear.CommandText = "DELETE FROM settings WHERE key = $key;";
        var clearKey = clear.Parameters.Add("$key", SqliteType.Text);
        Write(CaloriesKey, Calories, beforeEdit?.Calories);
        Write(ProteinKey, Protein, beforeEdit?.Protein);
        Write(CarbsKey, Carbs, beforeEdit?.Carbs);
        Write(FatKey, Fat, beforeEdit?.Fat);

        void Write(string targetKey, double? amount, double? previous)
        {
            if (beforeEdit.HasValue && amount == previous)
                return;

            if (amount is double known)
            {
                key.Value = targetKey;
                value.Value = known;
                command.ExecuteNonQuery();
            }
            else if (beforeEdit.HasValue)
            {
                clearKey.Value = targetKey;
                clear.ExecuteNonQuery();
            }
        }
    }
}
