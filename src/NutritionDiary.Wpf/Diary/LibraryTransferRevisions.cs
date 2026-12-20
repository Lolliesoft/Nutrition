using System.IO;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

internal sealed record LibraryTransferIdentity(Guid Id, Guid Revision, string Snapshot);

internal sealed class LibraryTransferRevisions
{
    internal const string MetadataColumns = "transfer_id, transfer_revision, transfer_snapshot";
    internal const string ReviewColumns = "version_key";
    internal const string CustomFoodReviews = "custom_food_transfer_reviews";
    internal const string SavedMealReviews = "saved_meal_transfer_reviews";
    internal static LibraryTransferRevisions CustomFoods { get; } = new("custom_foods", CustomFoodReviews);
    internal static LibraryTransferRevisions SavedMeals { get; } = new("saved_meals", SavedMealReviews);

    private readonly string table;
    private readonly string reviews;

    private LibraryTransferRevisions(string table, string reviews) => (this.table, this.reviews) = (table, reviews);

    internal void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE UNIQUE INDEX IF NOT EXISTS {table}_transfer ON {table}(transfer_id);
            CREATE TABLE IF NOT EXISTS {reviews} (version_key TEXT NOT NULL PRIMARY KEY);
            """;
        command.ExecuteNonQuery();
    }

    internal static LibraryTransferIdentity? ReadIdentity(SqliteDataReader row, int first)
    {
        if (row.IsDBNull(first) && row.IsDBNull(first + 1) && row.IsDBNull(first + 2))
            return null;
        if (row.IsDBNull(first) || row.IsDBNull(first + 1) || row.IsDBNull(first + 2) ||
            !Guid.TryParseExact(row.GetString(first), "N", out var id) || id == Guid.Empty ||
            !Guid.TryParseExact(row.GetString(first + 1), "N", out var revision) || revision == Guid.Empty ||
            !AndroidDiaryFile.IsWindowsFingerprint(row.GetString(first + 2)))
            throw new InvalidDataException("This library item has an unreadable transfer identity.");
        return new(id, revision, row.GetString(first + 2));
    }

    internal LibraryTransferIdentity ExportIdentity(SqliteTransaction transaction, object key, LibraryTransferIdentity? previous, string snapshot)
    {
        if (previous is not null && string.Equals(previous.Snapshot, snapshot, StringComparison.Ordinal))
            return previous;
        var identity = new LibraryTransferIdentity(previous?.Id ?? Guid.NewGuid(), Guid.NewGuid(), snapshot);
        WriteIdentity(transaction, key, identity);
        return identity;
    }

    internal void WriteIdentity(SqliteTransaction transaction, object key, LibraryTransferIdentity identity)
    {
        using var write = transaction.Connection!.CreateCommand();
        write.Transaction = transaction;
        write.CommandText = $"""
            UPDATE {table} SET transfer_id=$transfer, transfer_revision=$revision, transfer_snapshot=$snapshot WHERE id=$id;
            """;
        write.Parameters.AddWithValue("$id", key);
        write.Parameters.AddWithValue("$transfer", identity.Id.ToString("N"));
        write.Parameters.AddWithValue("$revision", identity.Revision.ToString("N"));
        write.Parameters.AddWithValue("$snapshot", identity.Snapshot);
        if (write.ExecuteNonQuery() != 1)
            throw new InvalidDataException("The library item could not be linked for future transfers.");
    }

    internal static string VersionKey(Guid id, Guid revision, string snapshot) => $"{id:N}:{revision:N}:{snapshot}";

    internal SqliteCommand FindReview(SqliteTransaction transaction) =>
        ReviewCommand(transaction, $"SELECT 1 FROM {reviews} WHERE version_key = $version;");

    internal SqliteCommand ReviewWriter(SqliteTransaction transaction) =>
        ReviewCommand(transaction, $"INSERT INTO {reviews} (version_key) VALUES ($version) ON CONFLICT DO NOTHING;");

    private static SqliteCommand ReviewCommand(SqliteTransaction transaction, string sql)
    {
        var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.Add("$version", SqliteType.Text);
        return command;
    }

    internal static void Remember(SqliteCommand writer, string version)
    {
        writer.Parameters["$version"].Value = version;
        writer.ExecuteNonQuery();
    }

    internal void RememberMatches(SqliteTransaction transaction, string[] versions)
    {
        if (versions.Length == 0)
            return;
        using var remember = ReviewWriter(transaction);
        foreach (string version in versions)
            Remember(remember, version);
    }
}
