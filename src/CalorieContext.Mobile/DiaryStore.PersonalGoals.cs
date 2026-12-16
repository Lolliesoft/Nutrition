using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal bool DatabaseExists => File.Exists(new SqliteConnectionStringBuilder(connectionString).DataSource);

    private static PersonalGoals ReadPersonalGoals(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM settings WHERE key = 'personal_goals';";
        try
        {
            return command.ExecuteScalar() switch
            {
                null => default,
                string json when json.Length <= 2048 &&
                    JsonSerializer.Deserialize(json, DiaryJsonContext.Default.PersonalGoals) is { IsValid: true } goals => goals,
                _ => throw new InvalidDataException("The diary contains unreadable personal goals.")
            };
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The diary contains unreadable personal goals.", error);
        }
    }

    private static void WriteGoalEdits(SqliteConnection db, SqliteTransaction transaction, ProfileSettings before,
        ProfileSettings after)
    {
        if (before.WaterGoal != after.WaterGoal)
        {
            if (after.WaterGoal is int amount && !WaterEntry.IsValidAmount(amount))
                throw new ArgumentException("Check the water goal.");
            if (ReadWaterGoal(db, transaction) != before.WaterGoal)
                throw new InvalidOperationException("The water goal changed. Reopen setup to review it.");
            WriteNumberSetting(db, transaction, WaterGoalKey, after.WaterGoal);
        }

        if (before.Goals == after.Goals) return;
        if (!after.Goals.IsValid) throw new ArgumentException("Check your personal goals.");
        if (ReadPersonalGoals(db, transaction) != before.Goals)
            throw new InvalidOperationException("Your goals changed. Reopen setup to review them.");
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM settings WHERE key = 'personal_goals';";
        if (after.Goals != default)
        {
            command.CommandText = """
                INSERT INTO settings (key, value) VALUES ('personal_goals', $json)
                ON CONFLICT (key) DO UPDATE SET value = excluded.value;
                """;
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(after.Goals, DiaryJsonContext.Default.PersonalGoals));
        }
        command.ExecuteNonQuery();
    }
}
