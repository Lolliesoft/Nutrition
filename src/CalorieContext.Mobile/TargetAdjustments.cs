using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// Stored on this device in kcal, independently of the diary and its backups.
internal enum TargetReviewThreshold { EveryChange = 0, Kcal25 = 25, Kcal50 = 50 }

// These numbers are part of the Android backup format.
internal enum TargetAdjustmentMode { Ask = 0, Automatic = 1, Fixed = 2 }
internal enum TargetChange
{
    Earlier = 0, Manual = 1, Profile = 2, ReviewedWeight = 3, ReviewedProfile = 4,
    AutomaticWeight = 5, AutomaticProfile = 6, Undo = 7, Imported = 8, Water = 9, Estimate = 10
}

internal static class TargetAdjustments
{
    // Compare the whole calories displayed in the review against the saved plan.
    // A smaller change doesn't move that baseline, so it can accumulate over time.
    internal static bool ShouldReview(this TargetReviewThreshold threshold, double? current, double? suggested)
    {
        if (current is not double saved || suggested is not double estimate ||
            !double.IsFinite(saved) || !double.IsFinite(estimate)) return false;
        if (!Enum.IsDefined(threshold)) threshold = TargetReviewThreshold.Kcal25;
        double difference = Math.Abs(Math.Round(estimate, MidpointRounding.AwayFromZero) -
            Math.Round(saved, MidpointRounding.AwayFromZero));
        return difference > 0 && difference >= (int)threshold;
    }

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
        return estimate is null ? null : ForEstimate(profile, estimate);
    }

    // An outgrown loss/gain goal can still have a valid maintenance estimate.
    // Re-run all normal eligibility checks and never apply this alternative silently.
    internal static EnergyEstimate? DisplayEstimate(ProfileSettings profile, BodyProfileStatus body)
    {
        var goals = profile.Goals.WithMethod(TargetMethod.Recommended);
        var standard = EnergyEstimate.Calculate(goals, body, profile.Advisor, out _);
        if (standard != null || profile.Goals.Method != TargetMethod.Recommended ||
            body.Current is not WeightCheckIn weight) return standard;
        double kg = weight.AmountIn(WeightUnit.Kilograms);
        bool reviewMaintenance = goals.Goal switch
        {
            WeightGoal.Lose => body.Bmi < 25 || kg <= body.Settings.TargetKg,
            WeightGoal.Gain => kg >= body.Settings.TargetKg,
            _ => false
        };
        return reviewMaintenance
            ? EnergyEstimate.Calculate(goals with { Goal = WeightGoal.Maintain }, body, profile.Advisor, out _)
            : null;
    }

    internal static DiaryTargets? ForEstimate(ProfileSettings profile, EnergyEstimate estimate)
    {
        var kcal = estimate.Targets.Calories;
        if (profile.Split is MacroSplit split) return split.Calculate(kcal);
        // Only Recommended owns unlinked grams. Explicit grams remain independent.
        return profile.Goals.Method == TargetMethod.Recommended
            ? estimate.Targets : profile.Targets with { Calories = kcal };
    }
}

internal sealed record TargetProposal(ProfileSettings Profile, BodyProfileStatus Body, DiaryTargets Proposed, TargetChange Reason)
{
    internal BodyProfileStatus? PreviousBody { get; init; }
    internal DateOnly? WeightStart { get; init; }
    internal string? MaintenanceReason { get; init; }
}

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
    internal TargetReviewThreshold? ReviewThreshold { get; set; }
    internal TargetReviewThreshold ReviewThresholdFor(ProfileSettings profile) =>
        ReviewThreshold ?? (profile.Goals.Method == TargetMethod.Recommended
            ? TargetReviewThreshold.EveryChange : TargetReviewThreshold.Kcal25);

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
    private TargetProposal? AdjustPlan(SqliteConnection db, SqliteTransaction tx, DayPlan before, bool fromWeight,
        WeightChange? change = null, bool reviewOnly = false)
    {
        var profile = ReadProfileSettings(db, tx);
        if (profile.Mode != TargetAdjustmentMode.Fixed && profile.Targets.Calories.HasValue)
        {
            var body = change?.After ?? ReadBodyProfile(db, tx);
            var today = PlanDay();
            bool defer = fromWeight && profile.Goals.Method == TargetMethod.Recommended;
            var targets = TargetAdjustments.Estimate(profile, body, out string reason);
            string? maintenanceReason = null;
            if (defer && targets is null && TargetAdjustments.DisplayEstimate(profile, body) is { } maintenance)
            {
                targets = TargetAdjustments.ForEstimate(profile, maintenance);
                maintenanceReason = reason;
            }
            if (body.Current?.Day <= today && targets is DiaryTargets next && next.Calories != profile.Targets.Calories)
            {
                DateOnly? start = defer ? today.AddDays(1) : null;
                // A user-confirmed Health Connect import may offer a review, never an automatic edit.
                if (profile.Mode == TargetAdjustmentMode.Ask || reviewOnly || maintenanceReason != null)
                {
                    RecordPlan(db, tx, before, TargetChange.Profile);
                    if (!ReviewThresholdFor(profile).ShouldReview(profile.Targets.Calories, next.Calories)) return null;
                    return new(profile, body, next, fromWeight ? TargetChange.ReviewedWeight : TargetChange.ReviewedProfile)
                    {
                        PreviousBody = change?.Before, WeightStart = start, MaintenanceReason = maintenanceReason
                    };
                }
                var cause = fromWeight ? TargetChange.AutomaticWeight : TargetChange.AutomaticProfile;
                var baseline = defer ? CurrentEffectivePlan(db, tx, today).Targets : profile.Targets;
                next.Save(tx, beforeEdit: profile.Targets);
                RecordPlan(db, tx, before, cause, startTomorrow: defer);
                if (!defer || UpcomingTargetDay(db, tx, today) != null)
                    WriteNotice(db, tx, new(Guid.NewGuid(), start ?? today, baseline, next, profile.Split, cause));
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
            bool pending = notice.Reason == TargetChange.AutomaticWeight && notice.Day > PlanDay();
            RecordPlan(db, tx, current, pending ? TargetChange.AutomaticWeight : TargetChange.Undo, startTomorrow: pending);
        }
        else WriteNotice(db, tx, null);
        tx.Commit();
        return true;
    }
}
