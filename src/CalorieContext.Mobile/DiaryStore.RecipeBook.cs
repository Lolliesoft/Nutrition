using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string InfoPrefix = "recipe_info_";
    private const string PhotoPrefix = "recipe_photo_";
    private const string ThumbPrefix = "recipe_thumb_";

    private static RecipeInfo ParseInfo(object value)
    {
        try
        {
            if (value is string json && json.Length <= 180000 &&
                JsonSerializer.Deserialize(json, DiaryJsonContext.Default.RecipeInfo) is { IsValid: true } info)
                return info;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid recipe details.", error); }
        throw new InvalidDataException("Invalid recipe details.");
    }

    private static void WriteInfo(SqliteConnection db, SqliteTransaction transaction, string id, RecipeInfo info) =>
        WriteImportRecord(db, transaction, InfoPrefix + id, JsonSerializer.Serialize(info, DiaryJsonContext.Default.RecipeInfo));

    internal void SetRecipeFavorite(string id, bool favorite)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT s.value FROM recipes r LEFT JOIN settings s ON s.key = $key WHERE r.id = $id;";
        command.Parameters.AddWithValue("$key", InfoPrefix + id);
        command.Parameters.AddWithValue("$id", id);
        var value = command.ExecuteScalar() ?? throw new InvalidDataException("The recipe was removed.");
        var info = value is DBNull ? RecipeInfo.Empty : ParseInfo(value);
        WriteInfo(db, transaction, id, info with { Favorite = favorite });
        transaction.Commit();
    }

    private static void WritePhoto(SqliteConnection db, SqliteTransaction transaction, string id, RecipePhoto? photo)
    {
        if (photo is null)
        {
            using var remove = db.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM settings WHERE key IN ($photo,$thumb);";
            remove.Parameters.AddWithValue("$photo", PhotoPrefix + id);
            remove.Parameters.AddWithValue("$thumb", ThumbPrefix + id);
            remove.ExecuteNonQuery();
            return;
        }
        if (!photo.IsValid) throw new InvalidDataException("Check the recipe photo.");
        WriteImportRecord(db, transaction, PhotoPrefix + id, Convert.ToBase64String(photo.Jpeg));
        WriteImportRecord(db, transaction, ThumbPrefix + id, Convert.ToBase64String(photo.Thumbnail));
    }

    private static byte[] DecodePhoto(object value, bool thumbnail)
    {
        int limit = thumbnail ? RecipePhoto.MaxPreviewBytes : RecipePhoto.MaxBytes;
        try
        {
            if (value is string encoded && encoded.Length <= (limit + 2) / 3 * 4)
            {
                byte[] bytes = Convert.FromBase64String(encoded);
                if (RecipePhoto.ValidImage(bytes, limit, thumbnail ? RecipePhoto.PreviewSide : RecipePhoto.LargestSide))
                    return bytes;
            }
        }
        catch (FormatException error) { throw new InvalidDataException("Invalid recipe photo.", error); }
        throw new InvalidDataException("Invalid recipe photo.");
    }

    // Only the library needs thumbnails. Meal planning and pantry calculations never load the photos.
    internal Dictionary<string, byte[]> ReadRecipeThumbnails()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT key, value FROM settings WHERE key GLOB '{ThumbPrefix}*';";
        using var reader = command.ExecuteReader();
        var thumbnails = new Dictionary<string, byte[]>();
        while (reader.Read()) thumbnails[reader.GetString(0)[ThumbPrefix.Length..]] = DecodePhoto(reader.GetValue(1), true);
        return thumbnails;
    }

    internal RecipePhoto? ReadRecipePhoto(string id)
    {
        using var db = Open();
        return ReadRecipePhoto(id, db, null);
    }

    private static RecipePhoto? ReadRecipePhoto(string id, SqliteConnection db, SqliteTransaction? transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT p.value, t.value FROM settings p JOIN settings t ON t.key=$thumb WHERE p.key=$photo;";
        command.Parameters.AddWithValue("$photo", PhotoPrefix + id);
        command.Parameters.AddWithValue("$thumb", ThumbPrefix + id);
        using var row = command.ExecuteReader();
        return row.Read() ? new(DecodePhoto(row.GetValue(0), false), DecodePhoto(row.GetValue(1), true)) : null;
    }

    private static int ValidateRecipePhotos(SqliteConnection db, IReadOnlyList<Recipe> recipes)
    {
        var ids = recipes.Select(recipe => recipe.Id).ToHashSet(StringComparer.Ordinal);
        using var command = db.CreateCommand();
        command.CommandText = $"""
            SELECT key, value FROM main.settings
            WHERE key GLOB '{PhotoPrefix}*' OR key GLOB '{ThumbPrefix}*' OR key GLOB '{InfoPrefix}*';
            """;
        using var rows = command.ExecuteReader();
        var photos = new HashSet<string>();
        var thumbnails = new HashSet<string>();
        while (rows.Read())
        {
            var key = rows.GetString(0);
            var prefix = key.StartsWith(PhotoPrefix, StringComparison.Ordinal) ? PhotoPrefix :
                key.StartsWith(ThumbPrefix, StringComparison.Ordinal) ? ThumbPrefix : InfoPrefix;
            string id = key[prefix.Length..];
            if (!ids.Contains(id)) throw new InvalidDataException("A recipe attachment has no matching recipe.");
            if (prefix == InfoPrefix) continue; // Already checked when reading recipes.
            DecodePhoto(rows.GetValue(1), prefix == ThumbPrefix);
            (prefix == ThumbPrefix ? thumbnails : photos).Add(id);
        }
        if (!photos.SetEquals(thumbnails)) throw new InvalidDataException("A recipe photo is incomplete.");
        return photos.Count;
    }
}
