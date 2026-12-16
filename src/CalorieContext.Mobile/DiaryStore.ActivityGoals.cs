using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal ActivityGoals ReadActivityGoals()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadActivityGoals(command);
    }

    private static ActivityGoals ReadActivityGoals(SqliteCommand command, bool validate = false)
    {
        command.CommandText = "SELECT value FROM settings WHERE key = 'connected_activity_goals';";
        var value = command.ExecuteScalar();
        if (value == null) return new();
        try
        {
            if (value is string json &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.ActivityGoals) is { IsValid: true } goals)
                return goals;
        }
        catch (JsonException) { }
        if (validate) throw new InvalidDataException("The activity goals in this backup are invalid.");
        return new();
    }

    internal void SaveActivityGoals(ActivityGoals goals)
    {
        if (!goals.IsValid) throw new ArgumentException("Check the activity goals.");
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO settings(key, value) VALUES('connected_activity_goals', $goals)
            ON CONFLICT(key) DO UPDATE SET value=excluded.value;
            """;
        command.Parameters.AddWithValue("$goals", JsonSerializer.Serialize(goals, DiaryJsonContext.Default.ActivityGoals));
        command.ExecuteNonQuery();
    }
}
