using System.Globalization;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal enum AndroidDiaryDisposition { Ready, AlreadyInWindows, PossibleMatch, LinkExisting, NeedsReview, Reviewed }

internal sealed record AndroidDiaryChange(AndroidDiaryFood Android, DiaryEntry Windows);
internal sealed record AndroidDiaryChoice(AndroidDiaryChange Change, bool UseAndroid);
internal sealed record AndroidDiaryPreviewRow(AndroidDiaryFood Food, AndroidDiaryDisposition Disposition, AndroidDiaryChange? Change = null);

internal sealed class AndroidDiaryReviewRequiredException() : Exception("Review the diary differences again before importing.");

internal readonly record struct AndroidDiaryImportResult(int Added, int AlreadyInWindows, DateOnly? LatestAddedDay)
{
    internal int Linked { get; init; }
    internal int Updated { get; init; }
    internal int KeptWindows { get; init; }
    internal DateOnly? LatestUpdatedDay { get; init; }
    internal DateOnly? LatestDiaryDay => new[] { LatestAddedDay, LatestUpdatedDay }.Max();
}

internal sealed class AndroidDiaryImport(string diaryPath)
{
    internal static void CreateTable(SqliteConnection db)
    {
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS android_diary_imports (
                transfer_id TEXT NOT NULL PRIMARY KEY,
                entry_id INTEGER REFERENCES entries(id) ON DELETE SET NULL,
                link_recorded INTEGER NOT NULL DEFAULT 0 CHECK (link_recorded IN (0,1))
            );
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT 1 FROM pragma_table_info('android_diary_imports') WHERE name='entry_id';";
        if (command.ExecuteScalar() is null)
        {
            command.CommandText = """
                ALTER TABLE android_diary_imports ADD COLUMN entry_id INTEGER REFERENCES entries(id) ON DELETE SET NULL;
                ALTER TABLE android_diary_imports ADD COLUMN link_recorded INTEGER NOT NULL DEFAULT 0 CHECK (link_recorded IN (0,1));
                """;
            command.ExecuteNonQuery();
        }
        command.CommandText = """
            CREATE UNIQUE INDEX IF NOT EXISTS android_diary_import_entry ON android_diary_imports(entry_id);
            CREATE TABLE IF NOT EXISTS android_diary_versions (
                transfer_id TEXT NOT NULL REFERENCES android_diary_imports(transfer_id) ON DELETE CASCADE,
                fingerprint TEXT NOT NULL,
                PRIMARY KEY (transfer_id, fingerprint)
            );
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    internal AndroidDiaryPreviewRow[] Preview(AndroidDiaryFile file)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return Plan(transaction, file).Select(item => item.Preview).ToArray();
    }

    internal AndroidDiaryImportResult Apply(AndroidDiaryFile file, IReadOnlySet<Guid> selected,
        IReadOnlyDictionary<Guid, AndroidDiaryChoice>? choices = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        var plan = Plan(transaction, file);
        var changes = plan.Select(item => item.Preview.Change).OfType<AndroidDiaryChange>().ToDictionary(change => change.Android.Id);
        if (changes.Count != (choices?.Count ?? 0) || choices is not null &&
            choices.Any(pair => !changes.TryGetValue(pair.Key, out var change) || change != pair.Value.Change))
            throw new AndroidDiaryReviewRequiredException();

        using var remember = db.CreateCommand();
        remember.Transaction = transaction;
        remember.CommandText = """
            INSERT INTO android_diary_imports (transfer_id, entry_id, link_recorded) VALUES ($id, $entry, 1)
            ON CONFLICT (transfer_id) DO UPDATE SET entry_id=excluded.entry_id, link_recorded=1;
            """;
        var id = remember.Parameters.Add("$id", SqliteType.Text);
        var entryId = remember.Parameters.Add("$entry", SqliteType.Integer);
        using var rememberVersion = db.CreateCommand();
        rememberVersion.Transaction = transaction;
        rememberVersion.CommandText = """
            INSERT INTO android_diary_versions (transfer_id, fingerprint) VALUES ($id, $fingerprint)
            ON CONFLICT (transfer_id, fingerprint) DO NOTHING;
            """;
        var versionId = rememberVersion.Parameters.Add("$id", SqliteType.Text);
        var fingerprint = rememberVersion.Parameters.Add("$fingerprint", SqliteType.Text);

        int added = 0;
        int alreadyInWindows = 0;
        int linked = 0;
        int updated = 0;
        int kept = 0;
        DateOnly? latest = null;
        DateOnly? latestUpdated = null;
        foreach (var item in plan)
        {
            var (food, disposition, change) = item.Preview;
            switch (disposition)
            {
                case AndroidDiaryDisposition.NeedsReview:
                    if (choices![food.Id].UseAndroid)
                    {
                        UpdateDiaryEntry(transaction, ToDiaryEntry(food, change!.Windows));
                        updated++;
                        if (latestUpdated is null || food.Day > latestUpdated)
                            latestUpdated = food.Day;
                    }
                    else kept++;
                    if (!item.HasLink) Remember(food.Id, item.Windows!.Id);
                    RememberVersion(food.Id, item.Fingerprint!);
                    break;
                case AndroidDiaryDisposition.LinkExisting:
                    if (selected.Contains(food.Id))
                    {
                        Remember(food.Id, item.Windows!.Id);
                        if (SnapshotMatches(food, item.Windows)) RememberVersion(food.Id, VersionOf(food));
                        linked++;
                    }
                    alreadyInWindows++;
                    break;
                case AndroidDiaryDisposition.AlreadyInWindows:
                    if (!item.HasImport) Remember(food.Id, item.Windows?.Id);
                    if (item.Windows is not null) RememberVersion(food.Id, VersionOf(food));
                    alreadyInWindows++;
                    break;
                case AndroidDiaryDisposition.Reviewed:
                    alreadyInWindows++;
                    break;
                default:
                    if (!selected.Contains(food.Id)) break;
                    long inserted = InsertEntry(transaction, ToDiaryEntry(food));
                    Remember(food.Id, inserted);
                    RememberVersion(food.Id, VersionOf(food));
                    added++;
                    if (latest is null || food.Day > latest)
                        latest = food.Day;
                    break;
            }
        }
        transaction.Commit();
        return new(added, alreadyInWindows, latest)
        {
            Linked = linked, Updated = updated, KeptWindows = kept, LatestUpdatedDay = latestUpdated
        };

        void Remember(Guid transferId, long? rowId)
        {
            id.Value = transferId.ToString("N");
            entryId.Value = (object?)rowId ?? DBNull.Value;
            remember.ExecuteNonQuery();
        }

        void RememberVersion(Guid transferId, string hash)
        {
            versionId.Value = transferId.ToString("N");
            fingerprint.Value = hash;
            rememberVersion.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = diaryPath, Mode = SqliteOpenMode.ReadWrite, ForeignKeys = true
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static ImportItem[] Plan(SqliteTransaction transaction, AndroidDiaryFile file)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT transfer_id, entry_id, link_recorded FROM android_diary_imports;";
        var requested = file.Entries.Select(entry => entry.Id).ToHashSet();
        var imports = new Dictionary<Guid, DiaryLink>();
        var linkedRows = new HashSet<long>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                var id = Guid.ParseExact(rows.GetString(0), "N");
                long? row = rows.IsDBNull(1) ? null : rows.GetInt64(1);
                if (row is long linked)
                    linkedRows.Add(linked);
                if (requested.Contains(id))
                    imports.Add(id, new(row, rows.GetBoolean(2)));
            }
        }

        var origins = file.Entries.Select(entry => entry.WindowsOrigin).OfType<string>()
            .GroupBy(origin => origin, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        // A null value means two or more Windows rows have the same recorded portion and macros.
        var possible = new Dictionary<DiaryEntryKey, DiaryEntry?>();
        var present = new Dictionary<string, DiaryEntry>(StringComparer.OrdinalIgnoreCase);
        var current = new Dictionary<long, DiaryEntry>();
        command.CommandText = $"""
            SELECT {EntryFields} FROM entries
            WHERE day BETWEEN $start AND $end OR id IN (SELECT value FROM json_each($links));
            """;
        command.Parameters.AddWithValue("$start", ReportRange.Key(file.Start));
        command.Parameters.AddWithValue("$end", ReportRange.Key(file.End));
        command.Parameters.AddWithValue("$links", JsonSerializer.Serialize(imports.Values.Select(link => link.EntryId).OfType<long>()));
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                var entry = ReadEntry(rows);
                if (!DateOnly.TryParseExact(entry.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    continue;
                var nutrition = entry.Nutrition;
                var key = new DiaryEntryKey(day, entry.Meal, entry.Name, entry.Serving, entry.Quantity,
                    nutrition.Calories, nutrition.Protein, nutrition.Carbs, nutrition.Fat);
                if (linkedRows.Contains(entry.Id))
                    current.Add(entry.Id, entry);
                if (!possible.TryAdd(key, entry))
                    possible[key] = null;
                if (origins.Count > 0)
                {
                    string fingerprint = key.WindowsFingerprint(entry.Id);
                    if (origins.ContainsKey(fingerprint))
                        present.Add(fingerprint, entry);
                }
            }
        }
        var repeated = file.Entries.GroupBy(entry => entry.MatchKey).Where(group => group.Skip(1).Any())
            .Select(group => group.Key).ToHashSet();
        var originalRows = present.Values.Select(entry => entry.Id).ToHashSet();
        var versions = new HashSet<(Guid Id, string Fingerprint)>();
        if (imports.Count > 0)
        {
            command.Parameters.Clear();
            command.CommandText = """
                SELECT transfer_id, fingerprint FROM android_diary_versions
                WHERE transfer_id IN (SELECT value FROM json_each($transfers));
                """;
            command.Parameters.AddWithValue("$transfers", JsonSerializer.Serialize(imports.Keys.Select(id => id.ToString("N"))));
            using var rows = command.ExecuteReader();
            while (rows.Read()) versions.Add((Guid.ParseExact(rows.GetString(0), "N"), rows.GetString(1)));
        }
        return file.Entries.Select(Match).ToArray();

        ImportItem Match(AndroidDiaryFood entry)
        {
            bool exact = possible.TryGetValue(entry.MatchKey, out var candidate);
            if (imports.TryGetValue(entry.Id, out var link))
            {
                if (link.EntryId is long id && current.TryGetValue(id, out var windows))
                    return Compare(entry, windows, hasLink: true);
                if (!link.Recorded && candidate is not null && !linkedRows.Contains(candidate.Id) && !repeated.Contains(entry.MatchKey))
                {
                    bool isOwnOrigin = entry.WindowsOrigin is string key && origins[key] == 1 &&
                        present.TryGetValue(key, out var originRow) && originRow.Id == candidate.Id;
                    if (!originalRows.Contains(candidate.Id) || isOwnOrigin)
                        return new(new(entry, AndroidDiaryDisposition.LinkExisting), candidate, HasImport: true);
                }
                return new(new(entry, AndroidDiaryDisposition.AlreadyInWindows), HasImport: true);
            }
            if (entry.WindowsOrigin is string origin && present.TryGetValue(origin, out var returned))
                return linkedRows.Contains(returned.Id) || origins[origin] != 1
                    ? new(new(entry, AndroidDiaryDisposition.AlreadyInWindows)) : Compare(entry, returned, hasLink: false);
            return new(new(entry, exact ? AndroidDiaryDisposition.PossibleMatch : AndroidDiaryDisposition.Ready));
        }

        ImportItem Compare(AndroidDiaryFood entry, DiaryEntry windows, bool hasLink)
        {
            if (SnapshotMatches(entry, windows))
                return new(new(entry, AndroidDiaryDisposition.AlreadyInWindows), windows, hasLink, hasLink);
            string revision = VersionOf(entry);
            if (versions.Contains((entry.Id, revision)))
                return new(new(entry, AndroidDiaryDisposition.Reviewed), windows, hasLink, hasLink);
            return new(new(entry, AndroidDiaryDisposition.NeedsReview, new(entry, windows)), windows, hasLink, hasLink, revision);
        }
    }

    private static bool SnapshotMatches(AndroidDiaryFood incoming, DiaryEntry current) =>
        current.Date == ReportRange.Key(incoming.Day) && current.Meal == incoming.Meal && current.Name == incoming.Name &&
        current.Serving == incoming.Serving && current.Quantity == incoming.Quantity && Snapshot(current.Nutrition) == incoming.Nutrition;

    internal static DiaryTransferNutrition Snapshot(Nutrients nutrition) =>
        new(nutrition.Calories, nutrition.Protein, nutrition.Carbs, nutrition.Fat, nutrition.Fiber, nutrition.SatFat,
            nutrition.Cholesterol, nutrition.Sodium, nutrition.Sugar, nutrition.Calcium, nutrition.AddedSugars, nutrition.Potassium,
            nutrition.Phosphorus, nutrition.Additional);

    private static string VersionOf(AndroidDiaryFood food) => (food with { WindowsOrigin = null }).SnapshotFingerprint();

    private static DiaryEntry ToDiaryEntry(AndroidDiaryFood food, DiaryEntry? fromWindows = null)
    {
        var value = food.Nutrition;
        var nutrition = new Nutrients(value.Calories, value.Carbs, value.Fat, value.Protein, value.Fiber,
            value.SaturatedFat, value.Cholesterol, value.Sodium, value.TotalSugars, value.Calcium)
        {
            AddedSugars = value.AddedSugars, Potassium = value.Potassium, Phosphorus = value.Phosphorus,
            Additional = value.Additional
        };
        var entry = new DiaryEntry(fromWindows?.Id ?? 0, ReportRange.Key(food.Day), food.Meal, food.Name, food.Serving, food.Quantity, nutrition);
        if (fromWindows is null || fromWindows.Name != food.Name) return entry;

        if (fromWindows.Serving == food.Serving)
        {
            double factor = food.Quantity / fromWindows.Quantity;
            if (double.IsFinite(factor) && factor > 0)
                nutrition = CarryWindowsNutrients(fromWindows.Nutrition.Scale(factor), nutrition);
        }
        return entry with { FoodId = fromWindows.FoodId, FoodKind = fromWindows.FoodKind, Nutrition = nutrition };
    }

    private static Nutrients CarryWindowsNutrients(Nutrients scaled, Nutrients incoming)
    {
        var sources = scaled.Sources;
        var compatible = sources is null ? null : new NutrientSources(
            Matching(sources.AddedSugars, scaled.AddedSugars, incoming.AddedSugars),
            Matching(sources.Potassium, scaled.Potassium, incoming.Potassium),
            Matching(sources.Phosphorus, scaled.Phosphorus, incoming.Phosphorus))
        {
            AvailableCarbohydrate = Matching(sources.AvailableCarbohydrate, scaled.Carbs, incoming.Carbs)
        };
        return incoming with
        {
            Oxalate = scaled.Oxalate is double oxalate && double.IsFinite(oxalate) ? oxalate : null,
            Sources = compatible is { AddedSugars: null, Potassium: null, Phosphorus: null, AvailableCarbohydrate: null } ? null : compatible
        };

        static NutrientSource? Matching(NutrientSource? source, double? expected, double? amount) =>
            expected is double known && double.IsFinite(known) && amount is double reported &&
            Math.Abs(known - reported) <= 1e-6 * Math.Max(1, Math.Abs(known)) ? source : null;
    }

    private sealed record DiaryLink(long? EntryId, bool Recorded);
    private sealed record ImportItem(AndroidDiaryPreviewRow Preview, DiaryEntry? Windows = null,
        bool HasImport = false, bool HasLink = false, string? Fingerprint = null);
}
