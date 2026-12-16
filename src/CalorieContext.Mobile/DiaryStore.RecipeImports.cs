using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// These keyed records travel with Android backups, independently of completed recipes and diary entries.
internal sealed partial class DiaryStore
{
    private const string ImportDraftPrefix = "recipe_import_draft_";
    private const string MatchesKey = "recipe_food_matches";
    private const int ImportJsonLimit = 8 * 1024 * 1024;

    internal IReadOnlyList<RecipeImportDraft> ReadRecipeDrafts()
    {
        using var db = Open();
        return ReadRecipeDrafts(db);
    }

    private static List<RecipeImportDraft> ReadRecipeDrafts(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT key, value FROM main.settings WHERE key GLOB '{ImportDraftPrefix}*' ORDER BY rowid DESC;";
        using var reader = command.ExecuteReader();
        var drafts = new List<RecipeImportDraft>();
        while (reader.Read())
        {
            try
            {
                if (reader.GetValue(1) is string json && json.Length <= ImportJsonLimit &&
                    JsonSerializer.Deserialize(json, DiaryJsonContext.Default.RecipeImportDraft) is { IsValid: true } draft &&
                    reader.GetString(0) == ImportDraftPrefix + draft.Id)
                {
                    drafts.Add(draft);
                    continue;
                }
            }
            catch (JsonException error) { throw new InvalidDataException("A recipe draft could not be read.", error); }
            throw new InvalidDataException("A recipe draft could not be read.");
        }
        return drafts;
    }

    internal void SaveRecipeDraft(RecipeImportDraft draft)
    {
        if (!draft.IsValid) throw new ArgumentException("Check the link or paste ingredients before saving this draft.");
        var json = JsonSerializer.Serialize(draft, DiaryJsonContext.Default.RecipeImportDraft);
        using var db = Open();
        WriteImportRecord(db, null, ImportDraftPrefix + draft.Id, json);
    }

    internal void DeleteRecipeDraft(string id)
    {
        using var db = Open();
        RemoveImportDraft(db, null, id);
    }

    private static void RemoveImportDraft(SqliteConnection db, SqliteTransaction? transaction, string id)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", ImportDraftPrefix + id);
        command.ExecuteNonQuery();
    }

    internal RecipeMatches ReadRecipeMatches()
    {
        using var db = Open();
        return ReadRecipeMatches(db);
    }

    private static RecipeMatches ReadRecipeMatches(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM main.settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", MatchesKey);
        var data = command.ExecuteScalar();
        if (data is null) return RecipeMatches.Empty;
        try
        {
            if (data is string json && json.Length <= ImportJsonLimit &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.RecipeMatches) is { IsValid: true } matches)
                return matches;
        }
        catch (JsonException error) { throw new InvalidDataException("Recipe matches could not be read.", error); }
        throw new InvalidDataException("Recipe matches could not be read.");
    }

    internal void RememberRecipeMatches(bool remember)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var options = remember ? ReadRecipeMatches(db, transaction) with { Remember = true } : RecipeMatches.Empty;
        WriteImportRecord(db, transaction, MatchesKey, JsonSerializer.Serialize(options, DiaryJsonContext.Default.RecipeMatches));
        transaction.Commit();
    }

    private static void WriteImportRecord(SqliteConnection db, SqliteTransaction? transaction, string key, string json)
    {
        if (json.Length > ImportJsonLimit) throw new ArgumentException("This recipe import is too large to save.");
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR REPLACE INTO settings(key, value) VALUES ($key, $value);";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", json);
        command.ExecuteNonQuery();
    }

    private static void FinishImport(SqliteConnection db, SqliteTransaction transaction, RecipeImportDraft draft, Recipe recipe)
    {
        RemoveImportDraft(db, transaction, draft.Id);
        var matches = ReadRecipeMatches(db, transaction);
        if (matches.Remember)
            WriteImportRecord(db, transaction, MatchesKey,
                JsonSerializer.Serialize(matches.Learn(draft, recipe), DiaryJsonContext.Default.RecipeMatches));
    }

    internal Recipe? FindImportedRecipe(string link)
    {
        string? key = RecipeShare.SourceKey(link);
        return key is null ? null : ReadRecipes().FirstOrDefault(recipe =>
            recipe.Reference is { } source && RecipeShare.SourceKey(source.Link) == key);
    }
}
