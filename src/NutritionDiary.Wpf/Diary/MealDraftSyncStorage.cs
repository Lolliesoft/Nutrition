using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Core;

internal sealed record MealDraftImportPlan(MealDraftChange[] Changes, string[] MatchingVersions)
{
    internal bool ChoicesMatch(IReadOnlyDictionary<DateOnly, MealDraftChoice>? choices) =>
        Changes.Length == (choices?.Count ?? 0) && (choices is null || Changes.All(change =>
            choices.TryGetValue(change.Day, out var choice) && SameChange(change, choice.Change)));

    private static bool SameChange(MealDraftChange current, MealDraftChange reviewed) => current.Day == reviewed.Day &&
        current.Incoming.Revision == reviewed.Incoming.Revision && current.HasLocalVersion == reviewed.HasLocalVersion &&
        current.Incoming.Draft.Foods.SequenceEqual(reviewed.Incoming.Draft.Foods) &&
        current.Local.Foods.SequenceEqual(reviewed.Local.Foods);
}

internal readonly record struct MealDraftImportCounts(int Added, int Updated, int Cleared, int Kept)
{
    internal string Summary => string.Join("\n", new[]
    {
        Line("Added", Added), Line("Updated", Updated), Line("Cleared", Cleared), Line("Kept", Kept)
    }.Where(line => line.Length > 0));

    private static string Line(string verb, int count) => count == 0 ? "" :
        $"{verb} {count:N0} Meal Planner {(count == 1 ? "draft" : "drafts")}.";
}

internal static class MealDraftSyncStorage
{
    internal const string VersionsTable = "meal_draft_versions";
    internal const string VersionColumns = "day, revision, snapshot";
    internal const string ReviewsTable = "meal_draft_reviews";
    internal const string ReviewColumns = "version_key";

    private sealed record Version(Guid Revision, string Snapshot)
    {
        internal string Key => $"{Revision:N}:{Snapshot}";
    }

    internal static void EnsureSchema(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {VersionsTable} (
                day TEXT NOT NULL PRIMARY KEY CHECK (length(day) = 10),
                revision TEXT NOT NULL CHECK (length(revision) = 32),
                snapshot TEXT NOT NULL CHECK (length(snapshot) = 64)
            );
            CREATE TABLE IF NOT EXISTS {ReviewsTable} (
                version_key TEXT NOT NULL PRIMARY KEY CHECK (length(version_key) = 97)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal static MealDraftTransfer[] Export(SqliteTransaction transaction, DateOnly from, DateOnly through,
        IReadOnlyDictionary<DateOnly, MealDraftSnapshot> local)
    {
        var versions = ReadVersions(transaction, from, through);
        using var remember = ReviewWriter(transaction);
        var transfers = new List<MealDraftTransfer>();
        foreach (var day in local.Keys.Union(versions.Keys).Order())
        {
            var draft = local.GetValueOrDefault(day) ?? new MealDraftSnapshot(day, []);
            string snapshot = draft.Fingerprint();
            if (!versions.TryGetValue(day, out var version) || version.Snapshot != snapshot)
            {
                version = new(Guid.NewGuid(), snapshot);
                WriteVersion(transaction, day, version);
            }
            Remember(remember, version.Key);
            transfers.Add(new(version.Revision, draft));
        }
        return transfers.ToArray();
    }

    internal static MealDraftImportPlan Plan(SqliteTransaction transaction, IReadOnlyList<MealDraftTransfer> incoming,
        Func<SqliteTransaction, DateOnly, DateOnly, Dictionary<DateOnly, MealDraftSnapshot>> readDrafts)
    {
        if (incoming.Count == 0)
            return new([], []);

        var from = incoming.Min(transfer => transfer.Draft.Day);
        var through = incoming.Max(transfer => transfer.Draft.Day);
        var local = readDrafts(transaction, from, through);
        var versions = ReadVersions(transaction, from, through);
        using var reviewed = Command(transaction, $"SELECT 1 FROM {ReviewsTable} WHERE version_key=$version;");
        var key = reviewed.Parameters.Add("$version", SqliteType.Text);
        var changes = new List<MealDraftChange>();
        var matches = new List<string>();
        foreach (var transfer in incoming.OrderBy(transfer => transfer.Draft.Day))
        {
            key.Value = new Version(transfer.Revision, transfer.Draft.Fingerprint()).Key;
            if (reviewed.ExecuteScalar() is not null)
                continue;

            var day = transfer.Draft.Day;
            var current = local.GetValueOrDefault(day) ?? new MealDraftSnapshot(day, []);
            if (current.Foods.SequenceEqual(transfer.Draft.Foods))
                matches.Add((string)key.Value);
            else
                changes.Add(new(transfer, current, versions.ContainsKey(day)));
        }
        return new(changes.ToArray(), matches.ToArray());
    }

    internal static MealDraftImportCounts Apply(SqliteTransaction transaction, MealDraftImportPlan plan,
        IReadOnlyDictionary<DateOnly, MealDraftChoice> choices, Action<SqliteTransaction, MealDraftSnapshot> writeDraft)
    {
        int added = 0, updated = 0, cleared = 0, kept = 0;
        using var remember = ReviewWriter(transaction);
        foreach (var change in plan.Changes)
        {
            var draft = change.Incoming.Draft;
            var version = new Version(change.Incoming.Revision, draft.Fingerprint());
            if (choices[draft.Day].UseIncoming)
            {
                writeDraft(transaction, draft);
                WriteVersion(transaction, draft.Day, version);
                if (draft.Foods.Length == 0) cleared++;
                else if (change.Local.Foods.Length == 0) added++;
                else updated++;
            }
            else kept++;
            Remember(remember, version.Key);
        }
        foreach (string version in plan.MatchingVersions)
            Remember(remember, version);
        return new(added, updated, cleared, kept);
    }

    internal static void RememberMatches(SqliteTransaction transaction, MealDraftImportPlan plan)
    {
        if (plan.MatchingVersions.Length == 0)
            return;
        using var remember = ReviewWriter(transaction);
        foreach (string version in plan.MatchingVersions)
            Remember(remember, version);
    }

    internal static void RecordLoggedDraft(SqliteTransaction transaction, DateOnly day)
    {
        // Give a later, identical draft a fresh version if the earlier draft was consumed.
        using var found = Command(transaction, $"SELECT 1 FROM {VersionsTable} WHERE day=$day;");
        found.Parameters.AddWithValue("$day", ReportRange.Key(day));
        if (found.ExecuteScalar() is not null)
            WriteVersion(transaction, day, new(Guid.NewGuid(), new MealDraftSnapshot(day, []).Fingerprint()));
    }

    internal static Dictionary<DateOnly, MealDraftSnapshot> ReadDrafts(SqliteTransaction transaction, string table, string columns,
        DateOnly from, DateOnly through, Func<SqliteDataReader, (DateOnly Day, MealDraftFood Food)> project)
    {
        using var command = Command(transaction, $"SELECT {columns} FROM {table} WHERE day BETWEEN $first AND $last ORDER BY day,id;");
        SetRange(command, from, through);
        using var rows = command.ExecuteReader();
        var days = new Dictionary<DateOnly, List<MealDraftFood>>();
        while (rows.Read())
        {
            var (day, food) = project(rows);
            if (!days.TryGetValue(day, out var foods))
                days.Add(day, foods = []);
            foods.Add(food);
        }
        return days.ToDictionary(pair => pair.Key, pair => new MealDraftSnapshot(pair.Key, pair.Value.ToArray()));
    }

    internal static void ValidateBackup(SqliteCommand command)
    {
        command.CommandText = $"SELECT {VersionColumns} FROM main.{VersionsTable};";
        using (var versions = command.ExecuteReader())
            while (versions.Read()) ReadVersion(versions);
        command.CommandText = $"SELECT {ReviewColumns} FROM main.{ReviewsTable};";
        using var reviews = command.ExecuteReader();
        while (reviews.Read())
        {
            string key = reviews.GetString(0);
            if (key.Length != 97 || key[32] != ':' || !Guid.TryParseExact(key.AsSpan(0, 32), "N", out var revision) ||
                revision == Guid.Empty || !AndroidDiaryFile.IsWindowsFingerprint(key[33..]))
                throw new InvalidDataException("The backup contains an unreadable Meal Planner review.");
        }
    }

    private static Dictionary<DateOnly, Version> ReadVersions(SqliteTransaction transaction, DateOnly from, DateOnly through)
    {
        using var command = Command(transaction, $"SELECT {VersionColumns} FROM {VersionsTable} WHERE day BETWEEN $first AND $last;");
        SetRange(command, from, through);
        using var rows = command.ExecuteReader();
        var versions = new Dictionary<DateOnly, Version>();
        while (rows.Read())
        {
            var (day, version) = ReadVersion(rows);
            versions.Add(day, version);
        }
        return versions;
    }

    private static (DateOnly Day, Version Version) ReadVersion(SqliteDataReader row)
    {
        if (!DateOnly.TryParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
            !Guid.TryParseExact(row.GetString(1), "N", out var revision) || revision == Guid.Empty ||
            !AndroidDiaryFile.IsWindowsFingerprint(row.GetString(2)))
            throw new InvalidDataException("The Meal Planner contains an unreadable draft version.");
        return (day, new(revision, row.GetString(2)));
    }

    private static void WriteVersion(SqliteTransaction transaction, DateOnly day, Version version)
    {
        using var command = Command(transaction, $"""
            INSERT INTO {VersionsTable} ({VersionColumns}) VALUES ($day,$revision,$snapshot)
            ON CONFLICT (day) DO UPDATE SET revision=excluded.revision,snapshot=excluded.snapshot;
            """);
        command.Parameters.AddWithValue("$day", ReportRange.Key(day));
        command.Parameters.AddWithValue("$revision", version.Revision.ToString("N"));
        command.Parameters.AddWithValue("$snapshot", version.Snapshot);
        command.ExecuteNonQuery();
    }

    private static void SetRange(SqliteCommand command, DateOnly from, DateOnly through)
    {
        command.Parameters.AddWithValue("$first", ReportRange.Key(from));
        command.Parameters.AddWithValue("$last", ReportRange.Key(through));
    }

    private static SqliteCommand Command(SqliteTransaction transaction, string sql)
    {
        var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static SqliteCommand ReviewWriter(SqliteTransaction transaction)
    {
        var command = Command(transaction, $"INSERT OR IGNORE INTO {ReviewsTable} ({ReviewColumns}) VALUES ($version);");
        command.Parameters.Add("$version", SqliteType.Text);
        return command;
    }

    private static void Remember(SqliteCommand command, string key)
    {
        command.Parameters["$version"].Value = key;
        command.ExecuteNonQuery();
    }
}
