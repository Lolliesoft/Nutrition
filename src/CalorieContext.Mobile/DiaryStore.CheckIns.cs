using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record WeightChange(BodyProfileStatus Before, BodyProfileStatus After, WeightGoal? Goal, string? FirstName);

internal sealed partial class DiaryStore
{
    private const string WeightClearsTable = "weight_checkin_clears";
    private const string ActivityTable = "activity_checkins";
    private const string ActivityFavoritePrefix = "activity_favorite:";
    private const string ManualFavoritePrefix = "manual_activity_favorite:";
    private const string HistoricActivityColumns = "id, day, name, minutes";
    private const string ActivityBackupColumns = "id, day, " + ActivityDiaryStorage.ActivityColumns;

    private static readonly string ActivityTableDefinition = $"""
        CREATE TABLE {ActivityTable} (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            day TEXT NOT NULL,
            name TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND {ActivityDiaryTransfer.MaxNameLength}),
            minutes REAL NOT NULL CHECK (minutes > 0),
            calories REAL NOT NULL DEFAULT 0 CHECK (calories >= 0),
            energy_method TEXT NOT NULL DEFAULT '{ActivityDiaryTransfer.UnavailableEnergy}',
            estimate_weight REAL,
            estimate_rate REAL,
            estimate_met REAL
        );
        """;

    private const string ActivityDayIndex = $"CREATE INDEX IF NOT EXISTS activity_checkins_day ON {ActivityTable}(day);";

    private static void CreateCheckInTables(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE weight_checkins (
                day TEXT PRIMARY KEY NOT NULL,
                amount REAL NOT NULL CHECK (amount > 0),
                unit TEXT NOT NULL CHECK (unit IN ('kg', 'lb'))
            );
            {ActivityTableDefinition}
            {ActivityDayIndex}
            """;
        command.ExecuteNonQuery();
    }

    private static void UpgradeActivityDiary(SqliteCommand command)
    {
        command.CommandText = $"SELECT 1 FROM pragma_table_info('{ActivityTable}') WHERE name = 'energy_method';";
        if (command.ExecuteScalar() is null)
        {
            command.CommandText = $"""
                ALTER TABLE {ActivityTable} RENAME TO activity_checkins_legacy;
                {ActivityTableDefinition}
                INSERT INTO {ActivityTable} ({HistoricActivityColumns})
                    SELECT {HistoricActivityColumns} FROM activity_checkins_legacy;
                UPDATE sqlite_sequence SET seq = max(seq, coalesce((SELECT seq FROM sqlite_sequence
                    WHERE name = 'activity_checkins_legacy'), 0)) WHERE name = '{ActivityTable}';
                INSERT INTO sqlite_sequence (name, seq) SELECT '{ActivityTable}', seq FROM sqlite_sequence
                    WHERE name = 'activity_checkins_legacy' AND NOT EXISTS
                        (SELECT 1 FROM sqlite_sequence WHERE name = '{ActivityTable}');
                DROP TABLE activity_checkins_legacy;
                {ActivityDayIndex}
                """;
            command.ExecuteNonQuery();
        }
        ActivityDiaryStorage.EnsureTable(command, ActivityTable);
    }

    internal CheckInDay ReadCheckInDay(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var weight = ReadWeights(db, transaction, day, day).SingleOrDefault();
        var unit = weight?.Unit ?? ReadPreferredWeightUnit(db, transaction);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var workouts = ReadWorkoutHistory(command, day, day).Entries.OrderBy(w => w.Activity.Id).ToArray();
        var estimateWeight = weight;
        if (estimateWeight == null)
        {
            command.Parameters.Clear();
            command.CommandText = "SELECT day, amount, unit FROM weight_checkins WHERE day < $day ORDER BY day DESC LIMIT 1;";
            command.Parameters.AddWithValue("$day", DayKey(day));
            using var reader = command.ExecuteReader();
            if (reader.Read()) estimateWeight = ReadWeight(reader);
        }
        return new CheckInDay(weight, workouts.Select(w => w.Activity).ToArray(), unit)
            { EstimateWeight = estimateWeight, Workouts = workouts };
    }

    internal (ActivityCheckIn[] Recent, string[] Favorites, string[] ManualFavorites) ReadActivityShortcuts(DateOnly through)
    {
        // Read both kinds of stars and the dated history from one consistent snapshot.
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return (ReadRecentActivities(command, through),
            ReadActivityFavorites(command).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            ReadActivityFavorites(command, manual: true).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal ActivityCheckIn[] ReadRecentActivities(DateOnly through)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadRecentActivities(command, through);
    }

    private static ActivityCheckIn[] ReadRecentActivities(SqliteCommand command, DateOnly through)
    {
        // Watch imports and manual entries share this table. Only the energy saved
        // with the check-in belongs here, not estimates from a linked workout.
        command.CommandText = $"""
            SELECT {ActivityBackupColumns} FROM {ActivityTable}
            WHERE day <= $through ORDER BY day DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$through", DayKey(through));
        using var rows = command.ExecuteReader();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recent = new List<ActivityCheckIn>(30);
        // Apply the limit after deduplication. SQLite NOCASE only folds ASCII.
        while (recent.Count < 30 && rows.Read())
        {
            string name = rows.GetString(2).Trim();
            if (!names.Add(name)) continue;
            var value = ActivityDiaryStorage.ReadActivity(rows, 2);
            recent.Add(new ActivityCheckIn(rows.GetInt64(0), ReadDayKey(rows.GetString(1)), name, value.Minutes)
                { Energy = value.Energy });
        }
        return recent.ToArray();
    }

    internal string[] ReadActivityFavorites(bool manual = false)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadActivityFavorites(command, manual).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool ValidActivityFavorite(string name) =>
        name.Length is > 0 and <= ActivityCheckIn.MaxNameLength && name == name.Trim() && !name.Any(char.IsControl);

    private static HashSet<string> ReadActivityFavorites(SqliteCommand command, bool manual = false)
    {
        var prefix = manual ? ManualFavoritePrefix : ActivityFavoritePrefix;
        command.Parameters.Clear();
        command.CommandText = "SELECT key, value IS 1 FROM settings WHERE key GLOB $pattern;";
        command.Parameters.AddWithValue("$pattern", prefix + "*");
        using var rows = command.ExecuteReader();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (rows.Read())
        {
            string name = rows.GetString(0)[prefix.Length..];
            if (!rows.GetBoolean(1) || !ValidActivityFavorite(name) || !names.Add(name))
                throw new InvalidDataException("Invalid activity favorite.");
        }
        return names;
    }

    internal void SetActivityFavorite(string name, bool favorite, bool manual = false)
    {
        ArgumentNullException.ThrowIfNull(name);
        name = name.Trim();
        if (!ValidActivityFavorite(name))
            throw new ArgumentException($"Enter an activity name up to {ActivityCheckIn.MaxNameLength} characters.", nameof(name));

        // Manual names may coincide with sports. Starring either must not convert the other.
        // The settings table travels with Android backups, including older diaries.
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (ReadActivityFavorites(command, manual).TryGetValue(name, out var saved) != favorite)
        {
            command.Parameters.Clear();
            command.CommandText = favorite
                ? "INSERT INTO settings (key, value) VALUES ($key, 1);"
                : "DELETE FROM settings WHERE key = $key;";
            command.Parameters.AddWithValue("$key", (manual ? ManualFavoritePrefix : ActivityFavoritePrefix) + (saved ?? name));
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    internal IReadOnlySet<DateOnly> ReadCheckInDays(DateOnly month) => ReadCheckInDays(month, includeDiary: false);

    internal IReadOnlySet<DateOnly> ReadHealthDays(DateOnly month) => ReadCheckInDays(month, includeDiary: true);

    private IReadOnlySet<DateOnly> ReadCheckInDays(DateOnly month, bool includeDiary)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT day FROM weight_checkins WHERE day BETWEEN $first AND $last
            UNION
            SELECT day FROM activity_checkins WHERE day BETWEEN $first AND $last
            """;
        if (includeDiary)
            command.CommandText += "\nUNION SELECT day FROM entries WHERE day BETWEEN $first AND $last" +
                $"\nUNION SELECT day FROM {BiometricsTable} WHERE day BETWEEN $first AND $last";
        BindDateRange(command, first, last);
        return ReadDayKeys(command);
    }

    internal WeekCheckIns ReadWeekCheckIns(DateOnly end)
    {
        end = DiaryWeek.ClampEnd(end);
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadWeekCheckIns(db, transaction, DiaryWeek.FirstDay(end), end);
    }

    private static WeekCheckIns ReadWeekCheckIns(SqliteConnection db, SqliteTransaction transaction, DateOnly first, DateOnly last)
    {
        var weights = ReadWeights(db, transaction, first, last);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT day, SUM(minutes), COUNT(*) FROM activity_checkins
            WHERE day BETWEEN $first AND $last GROUP BY day ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var reader = command.ExecuteReader();
        var totals = new List<ActivityDayTotal>();
        while (reader.Read())
            totals.Add(new ActivityDayTotal(ReadDayKey(reader.GetString(0)), reader.GetDouble(1), reader.GetInt32(2)));
        return new WeekCheckIns(weights, totals);
    }

    private static IReadOnlyList<WeightCheckIn> ReadWeights(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT day, amount, unit FROM weight_checkins WHERE day BETWEEN $first AND $last ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var reader = command.ExecuteReader();
        var weights = new List<WeightCheckIn>();
        while (reader.Read())
            weights.Add(ReadWeight(reader));
        return weights;
    }

    private static WeightCheckIn? ReadLatestWeight(SqliteConnection db, SqliteTransaction transaction, DateOnly? through = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT day, amount, unit FROM weight_checkins WHERE day <= $through ORDER BY day DESC LIMIT 1;";
        command.Parameters.AddWithValue("$through", DayKey(through ?? DateOnly.MaxValue));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadWeight(reader) : null;
    }

    private static WeightCheckIn ReadWeight(SqliteDataReader row)
    {
        var unit = ReadWeightUnit(row.GetString(2));
        var amount = row.GetDouble(1);
        if (!WeightCheckIn.IsValidAmount(amount, unit))
            throw new InvalidDataException("The diary contains an unreadable weight.");
        return new(ReadDayKey(row.GetString(0)), amount, unit);
    }

    private static WeightUnit ReadPreferredWeightUnit(SqliteConnection db, SqliteTransaction transaction)
    {
        if (ReadBodySettings(db, transaction).WeightUnit is { } preferred)
            return preferred;
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT unit FROM weight_checkins ORDER BY day DESC LIMIT 1;";
        return command.ExecuteScalar() is string unit ? ReadWeightUnit(unit) : WeightUnit.Pounds;
    }

    private static WeightUnit ReadWeightUnit(string unit) => unit switch
    {
        WeightDiaryTransfer.Kilograms => WeightUnit.Kilograms,
        WeightDiaryTransfer.Pounds => WeightUnit.Pounds,
        _ => throw new InvalidDataException("The diary contains an unreadable weight unit.")
    };

    private enum WeightWrite { CheckIn, Import, ConfirmedImport }

    // Programmatic imports never suggest or apply targets. Only an explicit save
    // from Health Connect can offer a review, even in automatic mode.
    internal bool TryImportWeight(WeightCheckIn weight) =>
        TryWriteWeight(weight, WeightWrite.Import, out _, out _);

    internal bool TryImportWeight(WeightCheckIn weight, out TargetProposal? review) =>
        TryImportWeight(weight, out review, out _);

    internal bool TryImportWeight(WeightCheckIn weight, out TargetProposal? review, out WeightChange? change) =>
        TryWriteWeight(weight, WeightWrite.ConfirmedImport, out review, out change);

    internal TargetProposal? SaveWeight(WeightCheckIn weight) => SaveWeight(weight, out _);

    internal TargetProposal? SaveWeight(WeightCheckIn weight, out WeightChange? change)
    {
        TryWriteWeight(weight, WeightWrite.CheckIn, out var review, out change);
        return review;
    }

    private bool TryWriteWeight(WeightCheckIn weight, WeightWrite source, out TargetProposal? review,
        out WeightChange? change)
    {
        review = null;
        change = null;
        if (!WeightCheckIn.IsValidAmount(weight.Amount, weight.Unit))
            throw new ArgumentOutOfRangeException(nameof(weight));
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        if (source != WeightWrite.CheckIn && ReadWeights(db, transaction, weight.Day, weight.Day).Count != 0)
            return false;
        var before = source == WeightWrite.Import ? null : ReadBodyProfile(db, transaction);
        var settings = WriteWeightWithGoalBaseline(db, transaction, weight, before?.Settings);
        if (before is not null && weight.Day <= PlanDay() &&
            (before.Current is null || weight.Day >= before.Current.Day) &&
            TargetAdjustments.WeightChanged(before.Current, weight))
        {
            var goals = ReadPersonalGoals(db, transaction);
            change = new(before, new(settings, weight), goals.Goal, goals.FirstName);
            review = AdjustPlan(db, transaction, CurrentPlan(db, transaction), fromWeight: true,
                change: change, reviewOnly: source == WeightWrite.ConfirmedImport);
        }
        transaction.Commit();
        return true;
    }

    private static BodyProfile WriteWeightWithGoalBaseline(SqliteConnection db, SqliteTransaction transaction,
        WeightCheckIn weight, BodyProfile? body = null)
    {
        WriteWeight(db, transaction, weight);
        body ??= ReadBodySettings(db, transaction);
        if (body is { TargetKg: not null, BaselineKg: null })
        {
            body = body with { BaselineKg = weight.AmountIn(WeightUnit.Kilograms) };
            WriteBodySettings(db, transaction, body);
        }
        return body;
    }

    private static void WriteWeight(SqliteConnection db, SqliteTransaction transaction, WeightCheckIn weight)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO weight_checkins (day, amount, unit) VALUES ($day, $amount, $unit)
            ON CONFLICT (day) DO UPDATE SET amount = excluded.amount, unit = excluded.unit;
            DELETE FROM {WeightClearsTable} WHERE day = $day;
            """;
        command.Parameters.AddWithValue("$day", DayKey(weight.Day));
        command.Parameters.AddWithValue("$amount", weight.Amount);
        command.Parameters.AddWithValue("$unit", WeightCheckIn.Symbol(weight.Unit));
        command.ExecuteNonQuery();
    }

    internal void DeleteWeight(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        ClearWeight(db, transaction, day, recordClear: false);
        transaction.Commit();
    }

    private static void ClearWeight(SqliteConnection db, SqliteTransaction transaction, DateOnly day, bool recordClear)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM weight_checkins WHERE day = $day;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        if (command.ExecuteNonQuery() == 0 && !recordClear)
            return;
        command.CommandText = $"INSERT INTO {WeightClearsTable} (day) VALUES ($day) ON CONFLICT (day) DO NOTHING;";
        command.ExecuteNonQuery();
    }

    private static void CreateWeightClearsTable(SqliteCommand command)
    {
        command.CommandText = $"CREATE TABLE IF NOT EXISTS {WeightClearsTable} (day TEXT NOT NULL PRIMARY KEY);";
        command.ExecuteNonQuery();
    }

    private static DiaryTransferWeight[] ReadWeightTransfer(SqliteConnection db, SqliteTransaction transaction,
        DateOnly first, DateOnly last)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT day, amount, unit FROM weight_checkins WHERE day BETWEEN $first AND $last
            UNION ALL
            SELECT day, NULL, NULL FROM {WeightClearsTable} WHERE day BETWEEN $first AND $last
            ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var rows = command.ExecuteReader();
        var weights = new List<DiaryTransferWeight>();
        while (rows.Read())
        {
            if (rows.IsDBNull(1))
                weights.Add(new(ReadDayKey(rows.GetString(0)), null));
            else
            {
                var weight = ReadWeight(rows);
                weights.Add(new(weight.Day, new(weight.Amount, WeightCheckIn.Symbol(weight.Unit))));
            }
        }
        return weights.ToArray();
    }

    private static WeightDiaryChange[] PlanWeightImport(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<DiaryTransferWeight> incoming)
    {
        if (incoming.Count == 0)
            return [];
        var local = ReadWeightTransfer(db, transaction, incoming.Min(item => item.Day), incoming.Max(item => item.Day))
            .ToDictionary(item => item.Day);
        return WeightDiaryTransfer.Compare(incoming, local);
    }

    internal void SaveActivity(ActivityCheckIn activity, WorkoutEntry? reviewed = null, WorkoutEntry[]? reviewedWatches = null)
    {
        string name = activity.Name.Trim();
        int maxNameLength = activity.Id == 0 ? ActivityCheckIn.MaxNameLength : ActivityDiaryTransfer.MaxNameLength;
        if (name.Length == 0 || name.Length > maxNameLength)
            throw new ArgumentException("Enter an activity name.", nameof(activity));
        if (!ActivityDiaryTransfer.IsValidMinutes(activity.Minutes) || activity.Id == 0 && !ActivityCheckIn.IsValidDuration(activity.Minutes))
            throw new ArgumentOutOfRangeException(nameof(activity));
        if (!ActivityDiaryTransfer.IsValid(new(name, activity.Minutes, activity.Energy)))
            throw new ArgumentException("Check the activity calories.", nameof(activity));

        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (reviewed != null || reviewedWatches != null)
        {
            var current = ReadWorkoutHistory(command, activity.Day, activity.Day).Entries;
            if (reviewed != null && (reviewed.Activity.Id != activity.Id || !current.Contains(reviewed)))
                throw new InvalidOperationException("This activity changed. Reopen the check-in to review it.");
            if (reviewedWatches != null && !ActivityCalories.SimilarWatches(current, activity).SequenceEqual(reviewedWatches))
                throw new InvalidOperationException("Saved workouts changed. Reopen this check-in to review possible matches.");
            command.Parameters.Clear();
        }
        command.CommandText = activity.Id == 0
            ? $"""
                INSERT INTO activity_checkins (day, {ActivityDiaryStorage.ActivityColumns})
                VALUES ($day, $name, $minutes, $calories, $method, $weight, $rate, $met);
                """
            : """
                UPDATE activity_checkins SET name = $name, minutes = $minutes, calories = $calories,
                    energy_method = $method, estimate_weight = $weight, estimate_rate = $rate, estimate_met = $met
                WHERE id = $id AND day = $day;
                """;
        if (activity.Id != 0)
            command.Parameters.AddWithValue("$id", activity.Id);
        command.Parameters.AddWithValue("$day", DayKey(activity.Day));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$minutes", activity.Minutes);
        command.Parameters.AddWithValue("$calories", activity.Energy?.Calories ?? 0);
        command.Parameters.AddWithValue("$method", activity.Energy?.Method ?? ActivityDiaryTransfer.UnavailableEnergy);
        command.Parameters.AddWithValue("$weight", (object?)activity.Energy?.Weight ?? DBNull.Value);
        command.Parameters.AddWithValue("$rate", (object?)activity.Energy?.Rate ?? DBNull.Value);
        command.Parameters.AddWithValue("$met", (object?)activity.Energy?.Met ?? DBNull.Value);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This activity is no longer available.");
        transaction.Commit();
    }

    internal void DeleteActivity(ActivityCheckIn activity)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM activity_checkins WHERE id = $id AND day = $day;";
        command.Parameters.AddWithValue("$id", activity.Id);
        command.Parameters.AddWithValue("$day", DayKey(activity.Day));
        command.ExecuteNonQuery();
    }
}
