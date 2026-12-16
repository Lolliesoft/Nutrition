using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal BodyProfileStatus ReadBodyProfile()
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        return ReadBodyProfile(db, transaction);
    }

    private static BodyProfileStatus ReadBodyProfile(SqliteConnection db, SqliteTransaction transaction) =>
        new(ReadBodySettings(db, transaction), ReadLatestWeight(db, transaction));

    private static BodyProfile ReadBodySettings(SqliteConnection db, SqliteTransaction? transaction = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT value FROM settings WHERE key = 'body_profile';";
        try
        {
            return command.ExecuteScalar() switch
            {
                null => new BodyProfile(),
                string json when JsonSerializer.Deserialize(json, DiaryJsonContext.Default.BodyProfile) is { IsValid: true } settings
                    => settings,
                _ => throw new InvalidDataException("The diary contains unreadable body measurements.")
            };
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The diary contains unreadable body measurements.", error);
        }
    }

    internal TargetProposal? SaveBodyProfile(BodyProfile original, BodyProfile edited, WeightCheckIn? firstWeight)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var before = CurrentPlan(db, transaction);
        var edit = new BodyProfileEdit(original, edited, firstWeight);
        WriteBodyProfile(db, transaction, edit);
        TargetProposal? review = null;
        if (TargetAdjustments.InputsChanged(default, default, edit))
            review = AdjustPlan(db, transaction, before, fromWeight: false);
        else
            RecordPlan(db, transaction, before, TargetChange.Profile);
        transaction.Commit();
        return review;
    }

    private static void WriteBodyProfile(SqliteConnection db, SqliteTransaction transaction, BodyProfileEdit change)
    {
        var (original, edited, firstWeight) = change;
        if (!edited.IsValid || firstWeight is { } initial && !WeightCheckIn.IsValidAmount(initial.Amount, initial.Unit))
            throw new ArgumentException("Enter valid measurements and weight values.");

        var current = ReadBodyProfile(db, transaction);
        var existing = current.Settings;
        // A simultaneous check-in can establish the baseline while the profile editor is open.
        if (existing with { BaselineKg = original.BaselineKg } != original)
            throw new InvalidOperationException("Body measurements changed. Reopen Profile to review the latest values.");
        if (firstWeight is not null)
        {
            if (current.Current is not null)
                throw new InvalidOperationException("A weight check-in already exists. Reopen Profile to see it.");
            WriteWeight(db, transaction, firstWeight);
        }
        double? baseline = null;
        if (edited.TargetKg is double target)
        {
            bool sameGoal = existing.TargetKg is double prior && Math.Abs(target - prior) < 0.00001;
            if (sameGoal)
                edited = edited with { TargetKg = existing.TargetKg };
            baseline = (sameGoal ? existing.BaselineKg : null)
                ?? (current.Current ?? firstWeight)?.AmountIn(WeightUnit.Kilograms);
        }
        WriteBodySettings(db, transaction, edited with { BaselineKg = baseline });
    }

    private static void WriteBodySettings(SqliteConnection db, SqliteTransaction transaction, BodyProfile settings)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings (key, value) VALUES ('body_profile', $value)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(settings, DiaryJsonContext.Default.BodyProfile));
        command.ExecuteNonQuery();
    }
}
