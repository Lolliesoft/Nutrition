using System.Globalization;
using System.Text.Json;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static NutritionDiary.Wpf.DiaryEntryStorage;

namespace NutritionDiary.Wpf;

internal enum AndroidDiaryDisposition { Ready, AlreadyInWindows, PossibleMatch, LinkExisting, NeedsReview, Reviewed }

internal sealed record AndroidDiaryChange(AndroidDiaryFood Android, DiaryEntry Windows);
internal sealed record AndroidDiaryChoice(AndroidDiaryChange Change, bool UseAndroid);
internal sealed record AndroidDiaryPreviewRow(AndroidDiaryFood Food, AndroidDiaryDisposition Disposition, AndroidDiaryChange? Change = null)
{
    internal bool CanInclude => Disposition is AndroidDiaryDisposition.Ready or AndroidDiaryDisposition.PossibleMatch or AndroidDiaryDisposition.LinkExisting;
}

internal sealed record AndroidDiaryTransferPreview(AndroidDiaryPreviewRow[] Foods, WaterDiaryChange[] Water,
    DiaryNoteChange[] Notes, WeightDiaryChange[] Weights);

internal sealed class AndroidDiaryReviewRequiredException() : Exception("Review the diary differences again before importing.");

internal readonly record struct AndroidDiaryImportResult(int Added, int AlreadyInWindows, DateOnly? LatestAddedDay)
{
    internal int Linked { get; init; }
    internal int Updated { get; init; }
    internal int KeptWindows { get; init; }
    internal DateOnly? LatestUpdatedDay { get; init; }
    internal int WaterUpdated { get; init; }
    internal int WaterKept { get; init; }
    internal DateOnly? LatestWaterDay { get; init; }
    internal int NotesUpdated { get; init; }
    internal int NotesKept { get; init; }
    internal DateOnly? LatestNoteDay { get; init; }
    internal int WeightsUpdated { get; init; }
    internal int WeightsKept { get; init; }
    internal DateOnly? LatestWeightDay { get; init; }
    internal DateOnly? LatestDiaryDay => new[] { LatestAddedDay, LatestUpdatedDay, LatestWaterDay, LatestNoteDay, LatestWeightDay }.Max();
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
                link_recorded INTEGER NOT NULL DEFAULT 0 CHECK (link_recorded IN (0,1)),
                export_origin TEXT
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
        command.CommandText = "SELECT 1 FROM pragma_table_info('android_diary_imports') WHERE name='export_origin';";
        if (command.ExecuteScalar() is null)
        {
            command.CommandText = "ALTER TABLE android_diary_imports ADD COLUMN export_origin TEXT;";
            command.ExecuteNonQuery();
        }
        command.CommandText = """
            CREATE UNIQUE INDEX IF NOT EXISTS android_diary_import_entry ON android_diary_imports(entry_id);
            CREATE TABLE IF NOT EXISTS android_diary_versions (
                transfer_id TEXT NOT NULL REFERENCES android_diary_imports(transfer_id) ON DELETE CASCADE,
                fingerprint TEXT NOT NULL,
                PRIMARY KEY (transfer_id, fingerprint)
            );
            CREATE TABLE IF NOT EXISTS android_shared_diary_reviews (
                fingerprint TEXT NOT NULL PRIMARY KEY
            );
            """;
        command.ExecuteNonQuery();
        DiaryWaterStorage.EnsureTable(command);
        DiaryNoteStorage.EnsureTable(command);
        DiaryWeightStorage.EnsureTable(command);
        transaction.Commit();
    }

    internal AndroidDiaryFile ReadForExport(DateOnly from, DateOnly through)
    {
        if (from > through)
            throw new ArgumentException("Choose an end date on or after the start date.");

        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {EntryFields}, link.transfer_id, link.export_origin
            FROM entries AS entry
            LEFT JOIN android_diary_imports AS link ON link.entry_id = entry.id
            WHERE day BETWEEN $first AND $last ORDER BY day, entry.id;
            """;
        command.Parameters.AddWithValue("$first", ReportRange.Key(from));
        command.Parameters.AddWithValue("$last", ReportRange.Key(through));

        var entries = new List<AndroidDiaryFood>();
        var newLinks = new List<(long Row, AndroidDiaryFood Snapshot)>();
        using (var rows = command.ExecuteReader())
        {
            int transferColumn = rows.GetOrdinal("transfer_id");
            int originColumn = rows.GetOrdinal("export_origin");
            while (rows.Read())
            {
                var entry = ReadEntry(rows);
                var day = DateOnly.ParseExact(entry.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool needsLink = rows.IsDBNull(transferColumn);
                var id = needsLink ? Guid.NewGuid() : Guid.ParseExact(rows.GetString(transferColumn), "N");
                var food = new AndroidDiaryFood(id, day, entry.Meal, entry.Name, entry.Serving, entry.Quantity, Snapshot(entry.Nutrition),
                    rows.IsDBNull(originColumn) ? null : rows.GetString(originColumn));
                if (needsLink)
                {
                    // Preserve this origin across Windows edits so Android can link an older backup entry.
                    food = food with { WindowsOrigin = food.MatchKey.WindowsFingerprint(entry.Id) };
                    newLinks.Add((entry.Id, food));
                }
                entries.Add(food);
            }
        }

        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO android_diary_imports (transfer_id, entry_id, link_recorded, export_origin) VALUES ($id, $row, 1, $origin);
            """;
        var transferId = command.Parameters.Add("$id", SqliteType.Text);
        var rowId = command.Parameters.Add("$row", SqliteType.Integer);
        var origin = command.Parameters.Add("$origin", SqliteType.Text);
        foreach (var link in newLinks)
        {
            transferId.Value = link.Snapshot.Id.ToString("N");
            rowId.Value = link.Row;
            origin.Value = link.Snapshot.WindowsOrigin!;
            command.ExecuteNonQuery();
        }
        var water = DiaryWaterStorage.ReadRange(transaction, from, through);
        var notes = DiaryNoteStorage.ReadRange(transaction, from, through);
        var weights = DiaryWeightStorage.ReadRange(transaction, from, through);
        transaction.Commit();
        return new(from, through, entries.ToArray()) { Water = water, Notes = notes, Weights = weights };
    }

    internal AndroidDiaryPreviewRow[] Preview(AndroidDiaryFile file, string? sharedFileFingerprint = null) =>
        Preview(file, out _, sharedFileFingerprint);

    internal AndroidDiaryPreviewRow[] Preview(AndroidDiaryFile file, out WaterDiaryChange[] water, string? sharedFileFingerprint = null)
        => Preview(file, out water, out _, sharedFileFingerprint);

    internal AndroidDiaryPreviewRow[] Preview(AndroidDiaryFile file, out WaterDiaryChange[] water, out DiaryNoteChange[] notes,
        string? sharedFileFingerprint = null)
    {
        var preview = PreviewTransfer(file, sharedFileFingerprint);
        water = preview.Water;
        notes = preview.Notes;
        return preview.Foods;
    }

    internal AndroidDiaryTransferPreview PreviewTransfer(AndroidDiaryFile file, string? sharedFileFingerprint = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: sharedFileFingerprint is null);
        var rows = Plan(transaction, file).Select(item => item.Preview).ToArray();
        var water = PlanWater(transaction, file);
        var notes = PlanNotes(transaction, file);
        var weights = PlanWeights(transaction, file);
        if (sharedFileFingerprint is not null && water.Length == 0 && notes.Length == 0 && weights.Length == 0 && rows.All(row =>
                row.Disposition is AndroidDiaryDisposition.AlreadyInWindows or AndroidDiaryDisposition.Reviewed))
        {
            RememberSharedFile(transaction, sharedFileFingerprint);
            transaction.Commit();
        }
        return new(rows, water, notes, weights);
    }

    internal AndroidDiaryImportResult Apply(AndroidDiaryFile file, IReadOnlySet<Guid> selected,
        IReadOnlyDictionary<Guid, AndroidDiaryChoice>? choices = null, string? sharedFileFingerprint = null,
        bool includeWater = false, IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? waterChoices = null,
        bool includeNotes = false, IReadOnlyDictionary<DateOnly, DiaryNoteChoice>? noteChoices = null,
        IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? weightChoices = null)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        var plan = Plan(transaction, file);
        var water = PlanWater(transaction, file);
        var notes = PlanNotes(transaction, file);
        var weights = PlanWeights(transaction, file);
        if (includeWater && !WaterDiaryTransfer.ChoicesMatch(water, waterChoices) ||
            includeNotes && !DiaryNoteTransfer.ChoicesMatch(notes, noteChoices) ||
            weightChoices is not null && !WeightDiaryTransfer.ChoicesMatch(weights, weightChoices))
            throw new AndroidDiaryReviewRequiredException();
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
        int waterUpdated = 0;
        int waterKept = 0;
        DateOnly? latestWaterDay = null;
        if (includeWater)
        {
            foreach (var change in water)
            {
                if (waterChoices![change.Day].UseIncoming)
                {
                    DiaryWaterStorage.WriteDay(transaction, ReportRange.Key(change.Day), change.IncomingMillilitres);
                    waterUpdated++;
                    latestWaterDay = change.Day;
                }
                else waterKept++;
            }
        }
        int notesUpdated = 0;
        int notesKept = 0;
        DateOnly? latestNoteDay = null;
        if (includeNotes)
        {
            foreach (var note in notes)
            {
                if (noteChoices![note.Day].UseIncoming)
                {
                    DiaryNoteStorage.WriteDay(transaction, ReportRange.Key(note.Day), note.IncomingText);
                    notesUpdated++;
                    latestNoteDay = note.Day;
                }
                else notesKept++;
            }
        }
        int weightsUpdated = 0;
        int weightsKept = 0;
        DateOnly? latestWeightDay = null;
        if (weightChoices is not null)
        {
            foreach (var weight in weights)
            {
                if (weightChoices[weight.Day].UseIncoming)
                {
                    DiaryWeightStorage.WriteDay(transaction, weight.Incoming);
                    weightsUpdated++;
                    latestWeightDay = weight.Day;
                }
                else weightsKept++;
            }
        }
        if (sharedFileFingerprint is not null && (includeWater || water.Length == 0) && (includeNotes || notes.Length == 0) &&
            (weightChoices is not null || weights.Length == 0) &&
            plan.All(item => !item.Preview.CanInclude || selected.Contains(item.Preview.Food.Id)))
            RememberSharedFile(transaction, sharedFileFingerprint);
        transaction.Commit();
        return new(added, alreadyInWindows, latest)
        {
            Linked = linked, Updated = updated, KeptWindows = kept, LatestUpdatedDay = latestUpdated,
            WaterUpdated = waterUpdated, WaterKept = waterKept, LatestWaterDay = latestWaterDay,
            NotesUpdated = notesUpdated, NotesKept = notesKept, LatestNoteDay = latestNoteDay,
            WeightsUpdated = weightsUpdated, WeightsKept = weightsKept, LatestWeightDay = latestWeightDay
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

    private static WaterDiaryChange[] PlanWater(SqliteTransaction transaction, AndroidDiaryFile file) =>
        file.Water.Length == 0 ? [] : WaterDiaryTransfer.Compare(file.Water,
            DiaryWaterStorage.ReadRange(transaction, file.Water.Min(row => row.Day), file.Water.Max(row => row.Day))
                .ToDictionary(row => row.Day, row => row.Millilitres));

    private static DiaryNoteChange[] PlanNotes(SqliteTransaction transaction, AndroidDiaryFile file) =>
        file.Notes.Length == 0 ? [] : DiaryNoteTransfer.Compare(file.Notes,
            DiaryNoteStorage.ReadRange(transaction, file.Notes.Min(note => note.Day), file.Notes.Max(note => note.Day))
                .ToDictionary(note => note.Day, note => note.Text));

    private static WeightDiaryChange[] PlanWeights(SqliteTransaction transaction, AndroidDiaryFile file) =>
        file.Weights.Length == 0 ? [] : WeightDiaryTransfer.Compare(file.Weights,
            DiaryWeightStorage.ReadRange(transaction, file.Weights.Min(item => item.Day), file.Weights.Max(item => item.Day))
                .ToDictionary(item => item.Day));

    internal bool HasReviewedSharedFile(string fingerprint)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM android_shared_diary_reviews WHERE fingerprint=$fingerprint;";
        command.Parameters.AddWithValue("$fingerprint", fingerprint);
        return command.ExecuteScalar() is not null;
    }

    private static void RememberSharedFile(SqliteTransaction transaction, string fingerprint)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO android_shared_diary_reviews (fingerprint) VALUES ($fingerprint)
            ON CONFLICT (fingerprint) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$fingerprint", fingerprint);
        command.ExecuteNonQuery();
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
