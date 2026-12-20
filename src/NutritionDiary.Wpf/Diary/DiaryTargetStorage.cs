using Microsoft.Data.Sqlite;

namespace CalorieContext.Core;

internal static class DiaryTargetStorage
{
    internal static DiaryTransferTargets Read(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT key, value FROM settings
            WHERE key IN ('{DiaryTargetTransfer.CaloriesKey}', '{DiaryTargetTransfer.ProteinKey}',
                '{DiaryTargetTransfer.CarbsKey}', '{DiaryTargetTransfer.FatKey}')
                AND typeof(value) IN ('integer', 'real');
            """;
        using var rows = command.ExecuteReader();
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        while (rows.Read())
        {
            double amount = rows.GetDouble(1);
            if (DiaryTargetTransfer.IsValidAmount(amount))
                values[rows.GetString(0)] = amount;
        }
        return new(Value(DiaryTargetTransfer.CaloriesKey), Value(DiaryTargetTransfer.ProteinKey),
            Value(DiaryTargetTransfer.CarbsKey), Value(DiaryTargetTransfer.FatKey));

        double? Value(string key) => values.TryGetValue(key, out var value) ? value : null;
    }

    internal static void Write(SqliteTransaction transaction, IEnumerable<(string Key, double? Amount)> targets)
    {
        var connection = transaction.Connection!;
        using var set = connection.CreateCommand();
        set.Transaction = transaction;
        set.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value;";
        var setKey = set.Parameters.Add("$key", SqliteType.Text);
        var value = set.Parameters.Add("$value", SqliteType.Real);

        using var clear = connection.CreateCommand();
        clear.Transaction = transaction;
        clear.CommandText = "DELETE FROM settings WHERE key = $key;";
        var clearKey = clear.Parameters.Add("$key", SqliteType.Text);

        foreach (var (key, amount) in targets)
        {
            if (amount is double known)
            {
                setKey.Value = key;
                value.Value = known;
                set.ExecuteNonQuery();
            }
            else
            {
                clearKey.Value = key;
                clear.ExecuteNonQuery();
            }
        }
    }

    internal static TargetDiaryChange[] Plan(SqliteTransaction transaction, DiaryTransferTargets? incoming) =>
        incoming is null ? [] : DiaryTargetTransfer.Compare(Read(transaction.Connection!, transaction), incoming);

    internal static (int Updated, int Kept) Apply(SqliteTransaction transaction, IReadOnlyList<TargetDiaryChange> changes,
        IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice> choices)
    {
        var selected = changes.Where(change => choices[change.Kind].UseIncoming)
            .Select(change => (DiaryTargetTransfer.Key(change.Kind), change.Incoming)).ToArray();
        Write(transaction, selected);
        return (selected.Length, changes.Count - selected.Length);
    }
}
