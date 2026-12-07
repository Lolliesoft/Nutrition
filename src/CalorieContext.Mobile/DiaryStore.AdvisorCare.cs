using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string AdvisorCareTable = "advisor_care";
    private const string AdvisorCareColumns = "id, preferences";

    private static void CreateAdvisorCareTable(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE {AdvisorCareTable} (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                preferences TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private static AdvisorCareSettings ReadAdvisorCare(SqliteConnection db, SqliteTransaction? transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT preferences FROM {AdvisorCareTable} WHERE id = 1;";
        return command.ExecuteScalar() is string json ? ParseAdvisorCare(json) : default;
    }

    private static AdvisorCareSettings ParseAdvisorCare(string json)
    {
        try
        {
            var settings = JsonSerializer.Deserialize(json, DiaryJsonContext.Default.AdvisorCareSettings);
            const CareCondition knownConditions = CareCondition.Hyperlipidemia | CareCondition.Gout | CareCondition.Ibs |
                CareCondition.Ibd | CareCondition.Pku | CareCondition.Dysphagia;
            const IngredientWatch knownWatch = IngredientWatch.Red40 | IngredientWatch.HighFructoseCornSyrup | IngredientWatch.Aspartame;
            if ((settings.Conditions & ~knownConditions) != 0 || (settings.Safety.Watch & ~knownWatch) != 0
                || settings.FoodLevel is < 3 or > 7 || settings.DrinkLevel is < 0 or > 4
                || settings.Preparation?.Length > AdvisorCareSettings.PreparationLimit)
                throw new InvalidDataException("The Health Advisor care plan contains unsupported values.");
            return settings;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The Health Advisor care plan could not be read.", error);
        }
    }

    private static void SaveAdvisorCare(SqliteConnection db, SqliteTransaction transaction, AdvisorCareSettings settings)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO {AdvisorCareTable} ({AdvisorCareColumns}) VALUES (1, $preferences)
            ON CONFLICT (id) DO UPDATE SET preferences = excluded.preferences;
            """;
        command.Parameters.AddWithValue("$preferences", JsonSerializer.Serialize(settings, DiaryJsonContext.Default.AdvisorCareSettings));
        command.ExecuteNonQuery();
    }
}
