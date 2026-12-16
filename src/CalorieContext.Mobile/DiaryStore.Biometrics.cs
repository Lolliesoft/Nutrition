using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    private const string BiometricsTable = "biometric_readings";
    private const string BiometricPins = "biometric_favorites";
    private const string BiometricFields = "metric, day, minute, value, unit, diastolic, pulse, context, note";

    private static void CreateBiometrics(SqliteCommand command)
    {
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS {BiometricsTable} (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                metric INTEGER NOT NULL,
                day TEXT NOT NULL,
                minute INTEGER NOT NULL CHECK(minute BETWEEN 0 AND 1439),
                value REAL NOT NULL CHECK(value >= 0),
                unit TEXT NOT NULL,
                diastolic REAL,
                pulse REAL,
                context TEXT NOT NULL,
                note TEXT NOT NULL CHECK(length(note) <= {BiometricReading.MaxNotes})
            );
            CREATE INDEX IF NOT EXISTS biometric_day ON {BiometricsTable}(day, minute, id);
            CREATE TABLE IF NOT EXISTS {BiometricPins} (
                position INTEGER PRIMARY KEY CHECK(position BETWEEN 0 AND 2),
                metric INTEGER NOT NULL UNIQUE
            );
            """;
        command.ExecuteNonQuery();
    }

    internal void SaveBiometricFavorites(IReadOnlyList<BioMetric> favorites)
    {
        if (!Measurement.ValidPins(favorites)) throw new ArgumentException("Choose three different measurements.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"DELETE FROM {BiometricPins};";
        command.ExecuteNonQuery();
        command.CommandText = $"INSERT INTO {BiometricPins} (position, metric) VALUES ($pos, $metric);";
        for (int i = 0; i < favorites.Count; i++)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$pos", i);
            command.Parameters.AddWithValue("$metric", (int)favorites[i]);
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static BioMetric[] ReadBiometricFavorites(SqliteCommand command)
    {
        command.CommandText = $"SELECT position, metric FROM {BiometricPins} ORDER BY position;";
        using var reader = command.ExecuteReader();
        var result = new List<BioMetric>();
        while (reader.Read())
        {
            if (reader.GetInt64(0) != result.Count || reader.GetInt64(1) is < 1 or > int.MaxValue)
                throw new InvalidDataException("Invalid biometric favorite.");
            result.Add((BioMetric)reader.GetInt32(1));
        }
        if (result.Count == 0) return Measurement.Defaults;
        if (!Measurement.ValidPins(result)) throw new InvalidDataException("Invalid biometric favorites.");
        return result.ToArray();
    }

    private static BiometricReading ReadBiometric(SqliteDataReader row)
    {
        if (row.GetInt64(0) <= 0 || row.GetInt64(1) is < 1 or > int.MaxValue || row.GetInt64(3) is < 0 or >= 1440)
            throw new InvalidDataException("Invalid biometric record.");
        var reading = new BiometricReading(row.GetInt64(0), (BioMetric)row.GetInt32(1),
            ReadDayKey(row.GetString(2)), row.GetInt32(3), row.GetDouble(4), row.GetString(5),
            Amount(row, 6), Amount(row, 7), row.GetString(8), row.GetString(9));
        if (reading.ValidationError() != null) throw new InvalidDataException("Invalid biometric reading.");
        return reading;
    }

    private static int ValidateBiometrics(SqliteCommand command)
    {
        ReadBiometricFavorites(command);
        command.CommandText = $"SELECT id, {BiometricFields} FROM {BiometricsTable};";
        using var reader = command.ExecuteReader();
        int count = 0;
        while (reader.Read())
        {
            ReadBiometric(reader);
            count++;
        }
        return count;
    }

    internal BiometricHistory ReadBiometrics(DateOnly last, int days = 7)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadBiometrics(db, tx, last, days);
    }

    private static BiometricHistory ReadBiometrics(SqliteConnection db, SqliteTransaction tx, DateOnly last, int days)
    {
        if (days is < 1 or > 366) throw new ArgumentOutOfRangeException(nameof(days));
        var first = BiometricHistory.Start(last, days);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var favorites = ReadBiometricFavorites(command);
        command.CommandText = $"""
            SELECT id, {BiometricFields} FROM {BiometricsTable} WHERE day BETWEEN $first AND $last
            ORDER BY day DESC, minute DESC, id DESC;
            """;
        BindDateRange(command, first, last);
        var readings = new List<BiometricReading>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) readings.Add(ReadBiometric(reader));
        var unit = ReadPreferredWeightUnit(db, tx);
        foreach (var weight in ReadWeights(db, tx, first, last))
            readings.Add(new(0, BioMetric.Weight, weight.Day, 0, weight.AmountIn(unit), WeightCheckIn.Symbol(unit)));
        return new(first, last, favorites, readings.ToArray());
    }

    // The editor supplies the original snapshot. Reject a stale edit or deletion, even after restore.
    internal bool TrySaveBiometric(BiometricReading? original, BiometricReading? value)
    {
        if ((original == null && value == null) || original is { Id: <= 0 } ||
            value != null && (value.Id != (original?.Id ?? 0) || value.ValidationError() != null ||
                original != null && value.Metric != original.Metric)) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        if (original != null)
        {
            command.CommandText = $"SELECT id, {BiometricFields} FROM {BiometricsTable} WHERE id = $id;";
            command.Parameters.AddWithValue("$id", original.Id);
            using var reader = command.ExecuteReader();
            if (!reader.Read() || ReadBiometric(reader) != original) return false;
        }
        if (value == null)
            command.CommandText = $"DELETE FROM {BiometricsTable} WHERE id = $id;";
        else
        {
            const string values = "$metric, $day, $minute, $value, $unit, $lower, $pulse, $context, $note";
            command.CommandText = original == null
                ? $"INSERT INTO {BiometricsTable} ({BiometricFields}) VALUES ({values});"
                : $"UPDATE {BiometricsTable} SET ({BiometricFields}) = ({values}) WHERE id = $id;";
            command.Parameters.AddWithValue("$metric", (int)value.Metric);
            command.Parameters.AddWithValue("$day", DayKey(value.Day));
            command.Parameters.AddWithValue("$minute", value.Minute);
            command.Parameters.AddWithValue("$value", value.Value);
            command.Parameters.AddWithValue("$unit", value.Unit);
            command.Parameters.AddWithValue("$lower", (object?)value.Diastolic ?? DBNull.Value);
            command.Parameters.AddWithValue("$pulse", (object?)value.Pulse ?? DBNull.Value);
            command.Parameters.AddWithValue("$context", value.Context);
            command.Parameters.AddWithValue("$note", value.Note);
        }
        if (command.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }
}
