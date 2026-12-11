using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private static void CreateCheckInTables(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE weight_checkins (
                day TEXT PRIMARY KEY NOT NULL,
                amount REAL NOT NULL CHECK (amount > 0),
                unit TEXT NOT NULL CHECK (unit IN ('kg', 'lb'))
            );
            CREATE TABLE activity_checkins (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                day TEXT NOT NULL,
                name TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND {ActivityCheckIn.MaxNameLength}),
                minutes INTEGER NOT NULL CHECK (minutes BETWEEN 1 AND {ActivityCheckIn.MaxMinutes})
            );
            CREATE INDEX activity_checkins_day ON activity_checkins (day);
            """;
        command.ExecuteNonQuery();
    }

    internal CheckInDay ReadCheckInDay(DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        var weight = ReadWeights(db, transaction, day, day).SingleOrDefault();
        var unit = weight?.Unit ?? ReadPreferredWeightUnit(db, transaction);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, name, minutes FROM activity_checkins WHERE day = $day ORDER BY id;
            """;
        command.Parameters.AddWithValue("$day", DayKey(day));
        using var reader = command.ExecuteReader();
        var activities = new List<ActivityCheckIn>();
        while (reader.Read())
            activities.Add(new ActivityCheckIn(reader.GetInt64(0), day, reader.GetString(1), reader.GetInt32(2)));
        return new CheckInDay(weight, activities, unit);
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
            command.CommandText += "\nUNION SELECT day FROM entries WHERE day BETWEEN $first AND $last";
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
            SELECT day, SUM(minutes) FROM activity_checkins
            WHERE day BETWEEN $first AND $last GROUP BY day ORDER BY day;
            """;
        BindDateRange(command, first, last);
        using var reader = command.ExecuteReader();
        var totals = new List<ActivityDayTotal>();
        while (reader.Read())
            totals.Add(new ActivityDayTotal(ReadDayKey(reader.GetString(0)), reader.GetInt64(1)));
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

    private static WeightCheckIn? ReadLatestWeight(SqliteConnection db, SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT day, amount, unit FROM weight_checkins ORDER BY day DESC LIMIT 1;";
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
        return command.ExecuteScalar() is string unit ? ReadWeightUnit(unit) : WeightUnit.Kilograms;
    }

    private static WeightUnit ReadWeightUnit(string unit) => unit switch
    {
        "kg" => WeightUnit.Kilograms,
        "lb" => WeightUnit.Pounds,
        _ => throw new InvalidDataException("The diary contains an unreadable weight unit.")
    };

    internal void SaveWeight(WeightCheckIn weight)
    {
        if (!WeightCheckIn.IsValidAmount(weight.Amount, weight.Unit))
            throw new ArgumentOutOfRangeException(nameof(weight));
        using var db = Open();
        using var transaction = db.BeginTransaction();
        WriteWeight(db, transaction, weight);
        var body = ReadBodySettings(db, transaction);
        if (body is { TargetKg: not null, BaselineKg: null })
            WriteBodySettings(db, transaction, body with { BaselineKg = weight.AmountIn(WeightUnit.Kilograms) });
        transaction.Commit();
    }

    private static void WriteWeight(SqliteConnection db, SqliteTransaction transaction, WeightCheckIn weight)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO weight_checkins (day, amount, unit) VALUES ($day, $amount, $unit)
            ON CONFLICT (day) DO UPDATE SET amount = excluded.amount, unit = excluded.unit;
            """;
        command.Parameters.AddWithValue("$day", DayKey(weight.Day));
        command.Parameters.AddWithValue("$amount", weight.Amount);
        command.Parameters.AddWithValue("$unit", WeightCheckIn.Symbol(weight.Unit));
        command.ExecuteNonQuery();
    }

    internal void DeleteWeight(DateOnly day)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM weight_checkins WHERE day = $day;";
        command.Parameters.AddWithValue("$day", DayKey(day));
        command.ExecuteNonQuery();
    }

    internal void SaveActivity(ActivityCheckIn activity)
    {
        string name = activity.Name.Trim();
        if (name.Length == 0 || name.Length > ActivityCheckIn.MaxNameLength)
            throw new ArgumentException("Enter an activity name.", nameof(activity));
        if (!ActivityCheckIn.IsValidDuration(activity.Minutes))
            throw new ArgumentOutOfRangeException(nameof(activity));

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = activity.Id == 0
            ? "INSERT INTO activity_checkins (day, name, minutes) VALUES ($day, $name, $minutes);"
            : "UPDATE activity_checkins SET name = $name, minutes = $minutes WHERE id = $id AND day = $day;";
        if (activity.Id != 0)
            command.Parameters.AddWithValue("$id", activity.Id);
        command.Parameters.AddWithValue("$day", DayKey(activity.Day));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$minutes", activity.Minutes);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("This activity is no longer available.");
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
