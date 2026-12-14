using System.Globalization;
using Microsoft.Data.Sqlite;
using static CalorieContext.Core.LibraryTransferRevisions;

namespace CalorieContext.Core;

internal sealed record LocalSavedMeal(long Id, SavedMealSnapshot Meal, LibraryTransferIdentity? Identity);
internal sealed record SavedMealImportPlan(SavedMealChange[] Changes, string[] MatchingVersions)
{
    internal static SavedMealImportPlan Empty { get; } = new([], []);

    internal bool ChoicesMatch(IReadOnlyDictionary<Guid, SavedMealChoice>? choices) =>
        choices is not null && choices.Count == Changes.Length && Changes.All(change =>
            choices.TryGetValue(change.Incoming.Id, out var choice) && Equivalent(change, choice.Change));

    private static bool Equivalent(SavedMealChange current, SavedMealChange reviewed) =>
        current.Kind == reviewed.Kind && current.LocalId == reviewed.LocalId && current.DestinationName == reviewed.DestinationName &&
        current.Incoming.Id == reviewed.Incoming.Id && current.Incoming.Revision == reviewed.Incoming.Revision &&
        current.Incoming.Meal.Fingerprint() == reviewed.Incoming.Meal.Fingerprint() &&
        current.Local?.Fingerprint() == reviewed.Local?.Fingerprint();
}

internal readonly record struct SavedMealImportCounts(int Added, int Updated, int Linked, int Kept, int Skipped)
{
    internal bool LibraryChanged => Added + Updated > 0;

    internal string Summary => string.Join("\n", new[]
    {
        Line(Added, "Added"), Line(Updated, "Updated"), Line(Linked, "Linked"), Line(Kept, "Kept"), Line(Skipped, "Skipped")
    }.Where(line => line.Length > 0));

    private static string Line(int count, string verb) => count == 0 ? "" : $"{verb} {count:N0} saved {(count == 1 ? "meal" : "meals")}.";
}

internal static class SavedMealSyncStorage
{
    internal const string BaseColumns = "id, name, source_meal";
    internal const string TransferColumns = BaseColumns + ", " + MetadataColumns;

    internal static void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = "SELECT name FROM pragma_table_info('saved_meals');";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var rows = command.ExecuteReader())
            while (rows.Read()) columns.Add(rows.GetString(0));
        foreach (string column in MetadataColumns.Split(", "))
        {
            if (columns.Contains(column)) continue;
            command.CommandText = $"ALTER TABLE saved_meals ADD COLUMN {column} TEXT;";
            command.ExecuteNonQuery();
        }
        SavedMeals.EnsureSchema(command);
    }

    internal static SavedMealTransfer[] Export(SqliteTransaction transaction, IReadOnlyList<LocalSavedMeal> local)
    {
        var result = new List<SavedMealTransfer>(local.Count);
        using var remember = SavedMeals.ReviewWriter(transaction);
        foreach (var row in local.Where(row => row.Meal.Foods.Length > 0))
        {
            string snapshot = row.Meal.Fingerprint();
            var identity = SavedMeals.ExportIdentity(transaction, row.Id, row.Identity, snapshot);
            Remember(remember, VersionKey(identity.Id, identity.Revision, snapshot));
            result.Add(new(identity.Id, identity.Revision, row.Meal));
        }
        return result.ToArray();
    }

    internal static SavedMealImportPlan Plan(SqliteTransaction transaction, IReadOnlyList<LocalSavedMeal> local,
        IReadOnlyList<SavedMealTransfer> incoming)
    {
        var byId = local.Where(row => row.Identity is not null).ToDictionary(row => row.Identity!.Id);
        var unlinked = local.Where(row => row.Identity is null).GroupBy(row => row.Meal.Fingerprint())
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var candidates = incoming.Select(meal => (Transfer: meal, Snapshot: meal.Meal.Fingerprint())).ToArray();
        var repeated = candidates.GroupBy(candidate => candidate.Snapshot).Where(group => group.Skip(1).Any())
            .Select(group => group.Key).ToHashSet();
        var names = local.Select(row => NameKey(row.Meal.Name)).ToHashSet(StringComparer.Ordinal);
        using var read = SavedMeals.FindReview(transaction);
        var version = read.Parameters["$version"];
        var changes = new List<SavedMealChange>();
        var matches = new List<string>();
        foreach (var (transfer, snapshot) in candidates)
        {
            string key = VersionKey(transfer.Id, transfer.Revision, snapshot);
            version.Value = key;
            if (read.ExecuteScalar() is not null)
                continue;

            string name = transfer.Meal.Name;
            if (byId.TryGetValue(transfer.Id, out var existing))
            {
                if (existing.Meal.Fingerprint() == snapshot)
                    matches.Add(key);
                else
                {
                    string destination = NameKey(existing.Meal.Name) == NameKey(name) ? name : ReserveName(names, name);
                    changes.Add(new(transfer, SavedMealChangeKind.Update, destination, existing.Meal, existing.Id));
                }
            }
            else if (!repeated.Contains(snapshot) && unlinked.TryGetValue(snapshot, out var match))
                changes.Add(new(transfer, SavedMealChangeKind.Link, name, match.Meal, match.Id));
            else
                changes.Add(new(transfer, SavedMealChangeKind.Add, ReserveName(names, name)));
        }
        return new(changes.ToArray(), matches.ToArray());
    }

    internal static SavedMealImportCounts Apply(SqliteTransaction transaction, SavedMealImportPlan plan,
        IReadOnlyDictionary<Guid, SavedMealChoice> choices, Func<SavedMealChange, long> writeMeal)
    {
        int added = 0, updated = 0, linked = 0, kept = 0, skipped = 0;
        using var remember = SavedMeals.ReviewWriter(transaction);
        foreach (var change in plan.Changes)
        {
            var transfer = change.Incoming;
            string snapshot = transfer.Meal.Fingerprint();
            if (choices[transfer.Id].UseIncoming)
            {
                long id = change.Kind == SavedMealChangeKind.Link ? change.LocalId!.Value : writeMeal(change);
                SavedMeals.WriteIdentity(transaction, id, new(transfer.Id, transfer.Revision, snapshot));
                switch (change.Kind)
                {
                    case SavedMealChangeKind.Add: added++; break;
                    case SavedMealChangeKind.Update: updated++; break;
                    case SavedMealChangeKind.Link: linked++; break;
                }
            }
            else if (change.Kind == SavedMealChangeKind.Update) kept++;
            else skipped++;
            Remember(remember, VersionKey(transfer.Id, transfer.Revision, snapshot));
        }
        foreach (string version in plan.MatchingVersions)
            Remember(remember, version);
        return new(added, updated, linked, kept, skipped);
    }

    internal static void RememberMatches(SqliteTransaction transaction, SavedMealImportPlan plan) =>
        SavedMeals.RememberMatches(transaction, plan.MatchingVersions);

    private static string ReserveName(HashSet<string> names, string requested)
    {
        string name = requested;
        for (int number = 2; !names.Add(NameKey(name)); number++)
        {
            string suffix = " (" + number.ToString(CultureInfo.InvariantCulture) + ")";
            string stem = requested[..Math.Min(requested.Length, SavedMealSnapshot.MaxTextLength - suffix.Length)];
            if (char.IsHighSurrogate(stem[^1])) stem = stem[..^1];
            name = stem.TrimEnd() + suffix;
        }
        return name;
    }

    // SQLite's NOCASE uniqueness folds ASCII case and compares text up to an embedded null.
    private static string NameKey(string value)
    {
        int terminator = value.IndexOf('\0');
        return string.Create(terminator < 0 ? value.Length : terminator, value, (span, name) =>
        {
            for (int index = 0; index < span.Length; index++)
                span[index] = name[index] is >= 'A' and <= 'Z' ? (char)(name[index] + ('a' - 'A')) : name[index];
        });
    }
}
