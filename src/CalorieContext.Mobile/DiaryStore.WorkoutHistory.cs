using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string WorkoutDetailsTable = "workout_details";
    private const string WorkoutDetailsFields = "activity_id, source_label, kind, metres, active_kcal, avg_bpm";

    private static void CreateWorkoutDetails(SqliteCommand command)
    {
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS workout_details (
                activity_id INTEGER PRIMARY KEY REFERENCES connected_workouts(activity_id) ON DELETE CASCADE,
                source_label TEXT NOT NULL,
                kind TEXT NOT NULL,
                metres REAL,
                active_kcal REAL,
                avg_bpm REAL
            );
            """;
        command.ExecuteNonQuery();
    }

    private static WorkoutDetails ReadWorkoutDetails(SqliteDataReader row, int index)
    {
        double? Number(int i) => row.IsDBNull(i) ? null : row.GetValue(i) is double or long ? row.GetDouble(i)
            : throw new InvalidDataException("Invalid workout measurement.");
        if (row.GetValue(index) is not string source || row.GetValue(index + 1) is not string kind)
            throw new InvalidDataException("Invalid workout source or activity type.");
        var details = new WorkoutDetails(source, kind, Number(index + 2), Number(index + 3), Number(index + 4));
        return details.Valid ? details : throw new InvalidDataException("Invalid workout details.");
    }

    private static void ValidateWorkoutDetails(SqliteCommand command)
    {
        command.CommandText = """
            SELECT w.activity_id, d.source_label, d.kind, d.metres, d.active_kcal, d.avg_bpm
            FROM workout_details d LEFT JOIN connected_workouts w ON w.activity_id=d.activity_id
            ORDER BY w.activity_id;
            """;
        using var rows = command.ExecuteReader();
        long? previous = null;
        while (rows.Read())
        {
            if (rows.IsDBNull(0) || previous == rows.GetInt64(0))
                throw new InvalidDataException("The backup contains an invalid workout link.");
            previous = rows.GetInt64(0);
            _ = ReadWorkoutDetails(rows, 1);
        }
    }

    internal WorkoutHistory ReadWorkoutHistory(DateOnly first, DateOnly last)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        return ReadWorkoutHistory(command, first, last);
    }

    private static WorkoutHistory ReadWorkoutHistory(SqliteCommand command, DateOnly first, DateOnly last)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT a.id, a.day, a.name, a.minutes, a.calories, a.energy_method, a.estimate_weight, a.estimate_rate,
                   a.estimate_met, w.workout_key, w.start_ms, w.end_ms, d.source_label, d.kind, d.metres, d.active_kcal, d.avg_bpm
            FROM activity_checkins a LEFT JOIN connected_workouts w ON w.activity_id=a.id
            LEFT JOIN workout_details d ON d.activity_id=a.id
            WHERE a.day BETWEEN $first AND $last ORDER BY a.day DESC, w.start_ms DESC, a.id DESC;
            """;
        command.Parameters.AddWithValue("$first", DayKey(first));
        command.Parameters.AddWithValue("$last", DayKey(last));
        using var rows = command.ExecuteReader();
        var entries = new List<WorkoutEntry>();
        while (rows.Read())
        {
            var value = CalorieContext.Core.ActivityDiaryStorage.ReadActivity(rows, 2);
            var activity = new ActivityCheckIn(rows.GetInt64(0), ReadDayKey(rows.GetString(1)), value.Name, value.Minutes)
                { Energy = value.Energy };
            entries.Add(new(activity, rows.IsDBNull(9) ? null : rows.GetString(9),
                rows.IsDBNull(10) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(10)),
                rows.IsDBNull(11) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(11)),
                rows.IsDBNull(12) ? null : ReadWorkoutDetails(rows, 12)));
        }
        return new(entries.ToArray());
    }

    private static void InsertDetails(SqliteCommand command, ConnectedWorkout workout, WorkoutDetails details)
    {
        if (!details.Valid || details.Source != WorkoutDetails.SourceLabel(workout.Source.Name) || details.Kind != workout.Name)
            throw new InvalidDataException("The workout details no longer match this session.");
        command.Parameters.Clear();
        command.CommandText = $"""
            INSERT INTO {WorkoutDetailsTable} ({WorkoutDetailsFields})
            SELECT activity_id, $source, $kind, $distance, $energy, $pulse FROM connected_workouts
            WHERE workout_key=$key AND start_ms=$start AND end_ms=$end;
            """;
        command.Parameters.AddWithValue("$source", details.Source);
        command.Parameters.AddWithValue("$kind", details.Kind);
        command.Parameters.AddWithValue("$distance", (object?)details.Metres ?? DBNull.Value);
        command.Parameters.AddWithValue("$energy", (object?)details.ActiveKcal ?? DBNull.Value);
        command.Parameters.AddWithValue("$pulse", (object?)details.AverageBpm ?? DBNull.Value);
        command.Parameters.AddWithValue("$key", workout.Key);
        command.Parameters.AddWithValue("$start", workout.Start.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$end", workout.End.ToUnixTimeMilliseconds());
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Workout no longer available.");
    }
}
