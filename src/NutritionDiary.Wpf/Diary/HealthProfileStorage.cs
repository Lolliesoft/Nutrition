using System.IO;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal static class HealthProfileStorage
{
    private const string CreateTable = """
        CREATE TABLE IF NOT EXISTS health_profile(id INTEGER PRIMARY KEY CHECK(id=1), json TEXT NOT NULL);
        """;

    internal static string Load(SqliteConnection connection, string diaryPath)
    {
        using var command = connection.CreateCommand();
        command.CommandText = CreateTable;
        command.ExecuteNonQuery();
        const string read = "SELECT json FROM health_profile WHERE id=1";
        command.CommandText = read;
        if (command.ExecuteScalar() is string saved) return saved;

        // Earlier versions keep the profile next to the diary. Import it once, leaving that file intact.
        string legacyPath = Path.Combine(Path.GetDirectoryName(diaryPath)!, "health-profile.json");
        string json;
        try { json = File.ReadAllText(legacyPath); }
        catch (FileNotFoundException) { json = "{}"; }

        command.CommandText = "INSERT INTO health_profile VALUES(1,$json) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$json", json);
        command.ExecuteNonQuery();
        command.CommandText = read;
        return (string)command.ExecuteScalar()!;
    }

    internal static void Save(SqliteConnection connection, string json)
    {
        using var command = connection.CreateCommand();
        command.CommandText = CreateTable + "INSERT INTO health_profile VALUES(1,$json) ON CONFLICT(id) DO UPDATE SET json=excluded.json";
        command.Parameters.AddWithValue("$json", json);
        command.ExecuteNonQuery();
    }
}
