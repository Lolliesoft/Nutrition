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

    // Also recognize substantially identical intervals from two different recording apps.
    // Use the longer duration so a short warm-up inside a longer session stays distinct.
    private static bool HasWorkout(SqliteCommand command, ConnectedWorkout workout)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM connected_workouts WHERE workout_key = $key
                OR (min(end_ms, $end) - max(start_ms, $start)) * 5 >= 4 * max(end_ms - start_ms, $end - $start));
            """;
        command.Parameters.AddWithValue("$key", workout.Key);
        command.Parameters.AddWithValue("$start", workout.Start.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$end", workout.End.ToUnixTimeMilliseconds());
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    internal HashSet<string> SavedWorkouts(IEnumerable<ConnectedWorkout> workouts)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return workouts.Where(w => HasWorkout(command, w)).Select(w => w.Key).ToHashSet();
    }

    internal bool TryImportWorkout(DateOnly day, ConnectedWorkout workout, string? sourceId, TimeZoneInfo zone, DateTimeOffset now)
    {
        if (!workout.Eligible(HealthDay.For(day, zone), now, sourceId))
            throw new InvalidDataException("This session is no longer available for this date and source.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        if (HasWorkout(command, workout)) return false;
        command.CommandText = """
            INSERT INTO activity_checkins (day, name, minutes) VALUES ($day, $name, $minutes);
            INSERT INTO connected_workouts (activity_id, workout_key, start_ms, end_ms)
                VALUES (last_insert_rowid(), $key, $start, $end);
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.Parameters.AddWithValue("$name", workout.Name);
        command.Parameters.AddWithValue("$minutes", workout.Minutes);
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }
}
