using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string WorkoutLinks = "connected_workouts";

    private static void CreateWorkoutLinks(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS connected_workouts (
                activity_id INTEGER PRIMARY KEY REFERENCES activity_checkins(id) ON DELETE CASCADE,
                workout_key TEXT UNIQUE NOT NULL CHECK(length(workout_key) = 64),
                start_ms INTEGER NOT NULL,
                end_ms INTEGER NOT NULL CHECK(end_ms > start_ms AND end_ms - start_ms <= 86400000)
            );
            """;
        command.ExecuteNonQuery();
    }

    private static void ValidateWorkoutLinks(SqliteCommand command)
    {
        command.CommandText = """
            SELECT count(*) FROM connected_workouts AS w LEFT JOIN activity_checkins AS a ON w.activity_id = a.id
            WHERE a.id IS NULL OR typeof(w.activity_id) <> 'integer'
                OR typeof(workout_key) <> 'text' OR length(workout_key) <> 64 OR workout_key GLOB '*[^0-9A-F]*'
                OR typeof(start_ms) <> 'integer' OR typeof(end_ms) <> 'integer'
                OR start_ms < -62135596800000 OR end_ms > 253402300799999 OR end_ms <= start_ms
                OR end_ms - start_ms > 86400000;
            """;
        if (Convert.ToInt64(command.ExecuteScalar()) != 0)
            throw new InvalidDataException("The backup contains an invalid workout reference.");
    }

    // Match globally by key or absolute time, independent of the source filter, the
    // diary day or an edited check-in name. Only read labels for overlapping intervals.
    private static RecordedWorkout? FindRecording(SqliteCommand command, ConnectedWorkout workout)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT w.workout_key, w.start_ms, w.end_ms, coalesce(d.source_label,'Health Connect'), coalesce(d.kind, a.name)
            FROM connected_workouts w
            JOIN activity_checkins a ON a.id=w.activity_id
            LEFT JOIN workout_details d ON d.activity_id=w.activity_id
            WHERE w.workout_key = $key OR (w.start_ms < $end AND w.end_ms > $start)
            ORDER BY w.activity_id;
            """;
        string key = workout.Key;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$start", workout.Start.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$end", workout.End.ToUnixTimeMilliseconds());
        using var rows = command.ExecuteReader();
        RecordedWorkout? best = null;
        while (rows.Read())
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(1));
            var end = DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(2));
            var overlap = rows.GetString(0) == key ? WorkoutOverlap.Exact : WorkoutReview.Compare(start, end, workout);
            if (overlap <= (best?.Overlap ?? WorkoutOverlap.None)) continue;
            best = new(rows.GetString(0), rows.GetString(3), rows.GetString(4), start, end, overlap);
            if (overlap == WorkoutOverlap.Exact) break;
        }
        return best;
    }

    internal HashSet<string> SavedWorkouts(IEnumerable<ConnectedWorkout> workouts) =>
        ReviewRecordings(workouts).Where(pair => pair.Value.Overlap is WorkoutOverlap.Exact or WorkoutOverlap.Duplicate)
            .Select(pair => pair.Key).ToHashSet();

    internal Dictionary<string, RecordedWorkout> ReviewRecordings(IEnumerable<ConnectedWorkout> workouts)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        var saved = new Dictionary<string, RecordedWorkout>();
        foreach (var workout in workouts)
            if (FindRecording(command, workout) is { } existing) saved[workout.Key] = existing;
        return saved;
    }

    internal bool TryImportWorkout(DateOnly day, ConnectedWorkout workout, string? sourceId, TimeZoneInfo zone, DateTimeOffset now,
        WorkoutDetails? details = null, ActivityCheckIn? link = null, bool allowSeparate = false, bool detailsOnly = false,
        WorkoutChoice? reviewed = null)
    {
        if (!workout.Eligible(HealthDay.For(day, zone), now, sourceId))
            throw new InvalidDataException("This session is no longer available for this date and source.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        bool added = ImportWorkout(command, day, workout, details, link, allowSeparate, detailsOnly, reviewed);
        transaction.Commit();
        return added;
    }

    internal void ImportWorkouts(IReadOnlyList<WorkoutImport> items, string? sourceId, TimeZoneInfo zone,
        DateTimeOffset now, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (items.Count == 0) throw new InvalidDataException("Select at least one session.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            if (!HealthConnectSummary.InRange(item.Day, today) ||
                !item.Workout.Eligible(HealthDay.For(item.Day, zone), now, sourceId) ||
                !ImportWorkout(command, item.Day, item.Workout, item.Details, null, false, false))
                throw new InvalidDataException("A session changed, overlaps or was already saved.");
        }
        token.ThrowIfCancellationRequested();
        transaction.Commit();
    }

    private static bool ImportWorkout(SqliteCommand command, DateOnly day, ConnectedWorkout workout,
        WorkoutDetails? details, ActivityCheckIn? link, bool allowSeparate, bool detailsOnly, WorkoutChoice? reviewed = null)
    {
        var history = ReadWorkoutHistory(command, day, day);
        if (detailsOnly)
        {
            // Older imports have no saved metrics. Only enrich the exact original record.
            if (details == null || !history.Entries.Any(e => e.Key == workout.Key && e.Details == null &&
                e.Start == workout.Start && e.End == workout.End)) return false;
        }
        else
        {
            var possible = history.PossibleMatches(workout);
            if (link != null ? !possible.Contains(link) : possible.Length > 0 && !allowSeparate)
                throw new InvalidDataException("Review possible matching check-ins before saving.");
            var existing = FindRecording(command, workout);
            // Bulk imports never get a review override. A partial overlap can be
            // saved individually only while the reviewed pair of sessions is unchanged.
            if (existing?.Overlap is WorkoutOverlap.Exact or WorkoutOverlap.Duplicate ||
                existing != reviewed?.Existing ||
                reviewed != null && (reviewed.Workout != workout || reviewed.Day != day ||
                    !possible.SequenceEqual(reviewed.Matches))) return false;
            command.Parameters.Clear();
            if (link == null)
            {
                command.CommandText = "INSERT INTO activity_checkins (day, name, minutes) VALUES ($day, $name, $minutes);";
                command.Parameters.AddWithValue("$day", DayKey(day));
                command.Parameters.AddWithValue("$name", workout.Name);
                command.Parameters.AddWithValue("$minutes", workout.Minutes);
                command.ExecuteNonQuery();
            }
            command.CommandText = """
                INSERT INTO connected_workouts (activity_id, workout_key, start_ms, end_ms)
                    VALUES (coalesce($id, last_insert_rowid()), $key, $start, $end);
                """;
            command.Parameters.AddWithValue("$id", (object?)link?.Id ?? DBNull.Value);
            command.Parameters.AddWithValue("$key", workout.Key);
            command.Parameters.AddWithValue("$start", workout.Start.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$end", workout.End.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }
        if (details != null) InsertDetails(command, workout, details);
        return true;
    }
}
