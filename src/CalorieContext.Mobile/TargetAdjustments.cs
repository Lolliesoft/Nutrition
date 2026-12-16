using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// These numbers are part of the Android backup format.
internal enum TargetAdjustmentMode { Ask = 0, Automatic = 1, Fixed = 2 }
internal enum TargetChange
{
    Earlier = 0, Manual = 1, Profile = 2, ReviewedWeight = 3, ReviewedProfile = 4,
    AutomaticWeight = 5, AutomaticProfile = 6, Undo = 7, Imported = 8, Water = 9, Estimate = 10
}

internal static class TargetAdjustments
{
    internal static string Label(this TargetAdjustmentMode mode) => mode switch
    {
        TargetAdjustmentMode.Ask => "Ask before updating",
        TargetAdjustmentMode.Automatic => "Automatically update",
        TargetAdjustmentMode.Fixed => "Keep targets fixed",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    internal static string Label(this TargetChange change) => change switch
    {
        TargetChange.Manual => "Edited manually",
        TargetChange.Profile => "Profile updated",
        TargetChange.ReviewedWeight => "Weight check-in · reviewed",
        TargetChange.ReviewedProfile => "Profile change · reviewed",
        TargetChange.AutomaticWeight => "Weight check-in · automatic",
        TargetChange.AutomaticProfile => "Profile change · automatic",
        TargetChange.Undo => "Automatic update undone",
        TargetChange.Imported => "Imported from Windows",
        TargetChange.Water => "Water goal updated",
        TargetChange.Estimate => "Estimate chosen in profile",
        _ => "Earlier plan"
    };

    internal static bool WeightChanged(WeightCheckIn? before, WeightCheckIn? after) =>
        after is not null && (before is null ||
            Math.Abs(before.AmountIn(WeightUnit.Kilograms) - after.AmountIn(WeightUnit.Kilograms)) > 0.00001);

    internal static bool InputsChanged(PersonalGoals previous, PersonalGoals next, BodyProfileEdit? body) =>
        previous.Age != next.Age || previous.Goal != next.Goal || previous.Activity != next.Activity ||
        body is not null && (body.FirstWeight is not null || body.Original.Sex != body.Settings.Sex ||
            body.Original.HeightCm != body.Settings.HeightCm);

    internal static DiaryTargets? Estimate(ProfileSettings profile, BodyProfileStatus body, out string reason)
    {
        var estimate = EnergyEstimate.Calculate(profile.Goals.WithMethod(TargetMethod.Recommended),
            body, profile.Advisor, out reason);
        if (estimate is null) return null;
        var kcal = estimate.Targets.Calories;
        if (profile.Split is MacroSplit split) return split.Calculate(kcal);
        // Only Recommended owns unlinked grams. Explicit grams remain independent.
        return profile.Goals.Method == TargetMethod.Recommended
            ? estimate.Targets : profile.Targets with { Calories = kcal };
    }
}

internal sealed record TargetProposal(ProfileSettings Profile, BodyProfileStatus Body, DiaryTargets Proposed, TargetChange Reason);

internal sealed record TargetNotice(Guid Id, DateOnly Day, DiaryTargets Before, DiaryTargets After,
    MacroSplit? Split, TargetChange Reason)
{
    internal bool IsValid => Id != Guid.Empty && Day != DateOnly.MinValue &&
        Reason is TargetChange.AutomaticWeight or TargetChange.AutomaticProfile &&
        Before.Calories.HasValue && After.Calories.HasValue && Before.Calories != After.Calories &&
        new DayPlan(Before, null, Split).IsValid && new DayPlan(After, null, Split).IsValid;
}

internal sealed partial class DiaryStore
{
    private const string AdjustmentKey = "target_adjustment";
    private const string NoticeKey = "target_notice";

    private static TargetAdjustmentMode? ReadAdjustment(SqliteConnection db, SqliteTransaction? tx = null)
    {
        if (PlanNumber(db, tx, AdjustmentKey) is not int number) return null;
        var mode = (TargetAdjustmentMode)number;
        return Enum.IsDefined(mode) ? mode : throw new InvalidDataException("Invalid daily target update setting.");
    }

    private static TargetNotice? ReadNotice(SqliteConnection db, SqliteTransaction? tx = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT value FROM settings WHERE key = $key;";
        command.Parameters.AddWithValue("$key", NoticeKey);
        try
        {
            return command.ExecuteScalar() switch
            {
                null => null,
                string json when json.Length <= 2048 &&
                    JsonSerializer.Deserialize(json, DiaryJsonContext.Default.TargetNotice) is { IsValid: true } notice => notice,
                _ => throw new InvalidDataException("Invalid automatic target change.")
            };
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid automatic target change.", error); }
    }

    private static void WriteNotice(SqliteConnection db, SqliteTransaction tx, TargetNotice? notice)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$key", NoticeKey);
        command.CommandText = "DELETE FROM settings WHERE key = $key;";
        if (notice is not null)
        {
            command.CommandText = "INSERT OR REPLACE INTO settings(key,value) VALUES ($key,$value);";
            command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(notice, DiaryJsonContext.Default.TargetNotice));
        }
        command.ExecuteNonQuery();
    }

    // Always evaluate the saved inputs inside the caller's transaction. Ask returns a draft
    // to review after commit. Automatic commits targets, history and the undo snapshot together.
    private TargetProposal? AdjustPlan(SqliteConnection db, SqliteTransaction tx, DayPlan before, bool fromWeight)
    {
        var profile = ReadProfileSettings(db, tx);
        if (profile.Mode != TargetAdjustmentMode.Fixed && profile.Targets.Calories.HasValue)
        {
            var body = ReadBodyProfile(db, tx);
            if (body.Current?.Day <= PlanDay() &&
                TargetAdjustments.Estimate(profile, body, out _) is DiaryTargets next &&
                next.Calories != profile.Targets.Calories)
            {
                if (profile.Mode == TargetAdjustmentMode.Ask)
                {
                    RecordPlan(db, tx, before, TargetChange.Profile);
                    return new(profile, body, next, fromWeight ? TargetChange.ReviewedWeight : TargetChange.ReviewedProfile);
                }
                var cause = fromWeight ? TargetChange.AutomaticWeight : TargetChange.AutomaticProfile;
                next.Save(tx, beforeEdit: profile.Targets);
                RecordPlan(db, tx, before, cause);
                WriteNotice(db, tx, new(Guid.NewGuid(), PlanDay(), profile.Targets, next, profile.Split, cause));
                return null;
            }
        }
        RecordPlan(db, tx, before, TargetChange.Profile);
        return null;
    }

    internal bool ResolveTargetNotice(Guid id, bool undo)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var notice = ReadNotice(db, tx);
        if (notice is null || notice.Id != id) return false;
        if (undo)
        {
            var current = CurrentPlan(db, tx);
            if (current.Targets != notice.After || current.Split != notice.Split) return false;
            notice.Before.Save(tx, beforeEdit: notice.After);
            RecordPlan(db, tx, current, TargetChange.Undo);
        }
        else WriteNotice(db, tx, null);
        tx.Commit();
        return true;
    }
}
