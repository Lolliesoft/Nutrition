using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

// A price belongs to one item and unit. Quantities always come from the current
// list. A weekly exchange file never implicitly changes these local defaults.
internal static class GroceryStorage
{
    private const string Prefix = "grocery_offer_";
    private static string Key(GroceryLine line) => Prefix + line.Key.Name.Length + "_" + line.Key.Name + line.Key.Unit;

    private static GroceryLine Decode(string key, string json)
    {
        try
        {
            if (json.Length < 10000 && JsonSerializer.Deserialize(json, OfferJson.Default.GroceryLine) is
                { Valid: true, Amount: null, Packs: not null } offer && Key(offer) == key) return offer;
        }
        catch (JsonException) { }
        throw new InvalidDataException("Check saved grocery packages.");
    }

    internal static void Validate(SqliteCommand command)
    {
        command.Parameters.Clear();
        command.CommandText = "SELECT key,value FROM settings WHERE key GLOB 'grocery_offer_*'";
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(1) is not string json) throw new InvalidDataException("Invalid grocery price.");
            _ = Decode(rows.GetString(0), json);
        }
    }

    internal static GroceryLine[] Load(SqliteConnection db, GroceryLine[] lines)
    {
        using var tx = db.BeginTransaction(deferred: true);
        return Load(db, tx, lines);
    }

    internal static GroceryLine[] Load(SqliteConnection db, SqliteTransaction tx, GroceryLine[] lines)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT value FROM settings WHERE key=$key";
        var key = cmd.Parameters.Add("$key", SqliteType.Text);
        return lines.Select(line =>
        {
            string id = Key(line);
            key.Value = id;
            var packs = cmd.ExecuteScalar() is string json ? Decode(id, json).Packs : null;
            return line with { Packs = packs };
        }).ToArray();
    }

    internal static bool Save(SqliteConnection db, GroceryLine line, PackageOptions? packages)
    {
        using var tx = db.BeginTransaction();
        if (!Save(db, tx, line, packages)) return false;
        tx.Commit();
        return true;
    }

    internal static bool Save(SqliteConnection db, SqliteTransaction tx, GroceryLine line, PackageOptions? packages)
    {
        if (!line.Valid || packages is { Valid: false }) throw new InvalidDataException("Check this grocery item and its package sizes.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        string key = Key(line);
        cmd.Parameters.AddWithValue("$key", key);
        cmd.CommandText = "SELECT value FROM settings WHERE key=$key";
        var original = cmd.ExecuteScalar() is string json ? Decode(key, json).Packs : null;
        if (original != line.Packs) return false;
        cmd.CommandText = "DELETE FROM settings WHERE key=$key";
        if (packages != null)
        {
            cmd.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES($key,$value)";
            var value = line with { Amount = null, Packs = packages };
            cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(value, OfferJson.Default.GroceryLine));
        }
        cmd.ExecuteNonQuery();
        return true;
    }
}

[JsonSerializable(typeof(GroceryLine))]
internal partial class OfferJson : JsonSerializerContext;
