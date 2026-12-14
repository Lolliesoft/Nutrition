using Microsoft.Data.Sqlite;
using static CalorieContext.Core.LibraryTransferRevisions;

namespace CalorieContext.Core;

internal sealed record LocalCustomFood(string Key, CustomFoodSnapshot Food, LibraryTransferIdentity? Identity);
internal sealed record CustomFoodImportPlan(CustomFoodChange[] Changes, string[] MatchingVersions)
{
    internal static CustomFoodImportPlan Empty { get; } = new([], []);

    internal bool ChoicesMatch(IReadOnlyDictionary<Guid, CustomFoodChoice>? choices) =>
        choices is not null && choices.Count == Changes.Length && Changes.All(change =>
            choices.TryGetValue(change.Incoming.Id, out var choice) && choice.Change == change);
}

internal readonly record struct CustomFoodImportCounts(int Added, int Updated, int Linked, int Kept, int Skipped)
{
    internal bool LibraryChanged => Added + Updated > 0;

    internal string Summary => string.Join("\n", new[]
    {
        Line(Added, "Added"), Line(Updated, "Updated"), Line(Linked, "Linked"), Line(Kept, "Kept"), Line(Skipped, "Skipped")
    }.Where(line => line.Length > 0));

    private static string Line(int count, string verb) => count == 0 ? "" : $"{verb} {count:N0} custom {(count == 1 ? "food" : "foods")}.";
}

internal static class CustomFoodSyncStorage
{
    internal const string MetadataColumns = LibraryTransferRevisions.MetadataColumns;
    internal const string ReviewsTable = CustomFoodReviews;
    internal const string ReviewColumns = LibraryTransferRevisions.ReviewColumns;

    internal static void EnsureSharedSchema(SqliteCommand command) => CustomFoods.EnsureSchema(command);

    internal static LibraryTransferIdentity? ReadIdentity(SqliteDataReader row, int first) => LibraryTransferRevisions.ReadIdentity(row, first);

    internal static CustomFoodTransfer[] Export(SqliteTransaction transaction, IReadOnlyList<LocalCustomFood> local)
    {
        var result = new List<CustomFoodTransfer>(local.Count);
        using var remember = CustomFoods.ReviewWriter(transaction);
        foreach (var row in local)
        {
            string snapshot = row.Food.Fingerprint();
            var identity = CustomFoods.ExportIdentity(transaction, row.Key, row.Identity, snapshot);
            var food = new CustomFoodTransfer(identity.Id, identity.Revision, row.Food);
            Remember(remember, VersionKey(food.Id, food.Revision, snapshot));
            result.Add(food);
        }
        return result.ToArray();
    }

    internal static CustomFoodImportPlan Plan(SqliteTransaction transaction, IReadOnlyList<LocalCustomFood> local,
        IReadOnlyList<CustomFoodTransfer> incoming)
    {
        var byId = local.Where(row => row.Identity is not null).ToDictionary(row => row.Identity!.Id);
        var unlinked = local.Where(row => row.Identity is null).GroupBy(row => row.Food)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        var repeated = incoming.GroupBy(food => food.Food).Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet();
        using var read = CustomFoods.FindReview(transaction);
        var version = read.Parameters["$version"];

        var changes = new List<CustomFoodChange>();
        var matches = new List<string>();
        foreach (var food in incoming)
        {
            string key = VersionKey(food.Id, food.Revision, food.Food.Fingerprint());
            version.Value = key;
            if (read.ExecuteScalar() is not null)
                continue;
            if (byId.TryGetValue(food.Id, out var existing))
            {
                if (existing.Food == food.Food)
                    matches.Add(key);
                else
                    changes.Add(new(food, CustomFoodChangeKind.Update, existing.Food, existing.Key));
            }
            else if (!repeated.Contains(food.Food) && unlinked.TryGetValue(food.Food, out var match))
            {
                changes.Add(new(food, CustomFoodChangeKind.Link, match.Food, match.Key));
            }
            else
                changes.Add(new(food, CustomFoodChangeKind.Add));
        }
        return new(changes.ToArray(), matches.ToArray());
    }

    internal static CustomFoodImportCounts Apply(SqliteTransaction transaction, CustomFoodImportPlan plan,
        IReadOnlyDictionary<Guid, CustomFoodChoice> choices, Func<CustomFoodChange, string> writeFood)
    {
        int added = 0, updated = 0, linked = 0, kept = 0, skipped = 0;
        using var remember = CustomFoods.ReviewWriter(transaction);
        foreach (var change in plan.Changes)
        {
            var food = change.Incoming;
            string snapshot = food.Food.Fingerprint();
            if (choices[food.Id].UseIncoming)
            {
                string key = change.Kind == CustomFoodChangeKind.Link ? change.LocalKey! : writeFood(change);
                CustomFoods.WriteIdentity(transaction, key, new(food.Id, food.Revision, snapshot));
                switch (change.Kind)
                {
                    case CustomFoodChangeKind.Add: added++; break;
                    case CustomFoodChangeKind.Update: updated++; break;
                    case CustomFoodChangeKind.Link: linked++; break;
                }
            }
            else if (change.Kind == CustomFoodChangeKind.Update) kept++;
            else skipped++;
            Remember(remember, VersionKey(food.Id, food.Revision, snapshot));
        }
        foreach (string version in plan.MatchingVersions)
            Remember(remember, version);
        return new(added, updated, linked, kept, skipped);
    }

    internal static void RememberMatches(SqliteTransaction transaction, CustomFoodImportPlan plan) =>
        CustomFoods.RememberMatches(transaction, plan.MatchingVersions);
}
