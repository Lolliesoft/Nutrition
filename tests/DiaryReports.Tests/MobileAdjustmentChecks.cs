using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileAdjustmentChecks
{
    private static readonly DateOnly First = new(2026, 12, 12);
    private static readonly MacroSplit Split = new(27, 43);

    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-adjustments-");
        try
        {
            CheckReview(folder.FullName);
            CheckThresholds(folder.FullName);
            CheckConfirmedWeight(folder.FullName);
            CheckAutomatic(folder.FullName);
            CheckProfile(folder.FullName);
            CheckOverrides(folder.FullName);
            CheckFailures(folder.FullName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static DiaryStore Create(string path, Func<DateOnly> clock, TargetMethod method,
        TargetAdjustmentMode? mode = null, MacroSplit? split = null)
    {
        var diary = new DiaryStore(path) { PlanDay = clock };
        var body = diary.ReadBodyProfile();
        var edit = new BodyProfileEdit(body.Settings, new BodyProfile(180, HeightUnit.Centimeters,
            WeightUnit.Kilograms, BodySex.Male), new(First, 80, WeightUnit.Kilograms));
        var goals = new PersonalGoals("Sam", 40, WeightGoal.Maintain, ActivityLevel.Moderate, false).WithMethod(method);
        var estimate = EnergyEstimate.Calculate(goals.WithMethod(TargetMethod.Recommended),
            new(edit.Settings, edit.FirstWeight), default, out _)!.Targets;
        var targets = split?.Calculate(estimate.Calories) ?? estimate;
        diary.SaveProfileSettings(default, new(targets, default, goals, 2000, split, WaterUnit.Litres, mode), edit, body);
        return diary;
    }

    private static void CheckReview(string folder)
    {
        var day = First;
        var diary = Create(Path.Combine(folder, "review.sqlite"), () => day, TargetMethod.Recommended);
        diary.ReviewThreshold = TargetReviewThreshold.EveryChange;
        var original = diary.ReadProfileSettings();
        Require(original.Mode == TargetAdjustmentMode.Ask && original.Adjustment is null, "Upgrading must not opt in.");
        day = day.AddDays(1);
        var preview = diary.SaveWeight(new(day, 79, WeightUnit.Kilograms))!;
        Require(preview.Reason == TargetChange.ReviewedWeight && preview.Body.Current?.Amount == 79 &&
            preview.Proposed == EnergyEstimate.Calculate(original.Goals, preview.Body, default, out _)!.Targets &&
            preview.Proposed.Protein != original.Targets.Protein && diary.ReadProfileSettings() == original &&
            diary.ReadPlanHistory().Count == 1 && diary.ReadDailyOverview(day, day).TargetUpdate is null,
            "Ask saves only the check-in and previews the new recommended macros.");
        Require(diary.SaveWeight(new(day, 79, WeightUnit.Kilograms)) is null &&
            diary.SaveWeight(new(First, 70, WeightUnit.Kilograms)) is null,
            "Duplicate and older check-ins after declining cannot repeat an offer.");
        var newer = diary.SaveWeight(new(day, 78, WeightUnit.Kilograms))!;
        try
        {
            Accept(preview);
            throw new Exception("Stale weight preview was applied.");
        }
        catch (InvalidOperationException) { }
        Accept(newer);
        Require(diary.ReadPlanHistory()[0].Plan.Reason == TargetChange.ReviewedWeight &&
            diary.ReadTargets() == newer.Proposed && diary.ReadDayWithTargets(First).Targets == original.Targets &&
            diary.ReadDailyOverview(day, day).TargetUpdate is null, "Save reviewed targets only from today.");
        var saved = diary.ReadProfileSettings();
        var updated = saved with { Goals = saved.Goals with { Age = 41 } };
        var age = diary.SaveProfileSettings(saved, updated)!;
        Require(age.Reason == TargetChange.ReviewedProfile && age.Profile == updated && diary.ReadProfileSettings() == updated,
            "Profile changes are saved even when an estimate is declined.");
        Accept(age);
        Require(diary.ReadPlanHistory()[0].Plan.Reason == TargetChange.ReviewedProfile, "Reviewed profile history.");
        Console.WriteLine("Android target review passed for old plans, decline, stale estimates, manual acceptance and history.");

        void Accept(TargetProposal proposal) => diary.SaveProfileSettings(proposal.Profile,
            proposal.Profile with { Targets = proposal.Proposed }, estimateBasis: proposal.Body, explicitChange: proposal.Reason);
    }

    private static void CheckThresholds(string folder)
    {
        var day = First;
        var diary = Create(Path.Combine(folder, "threshold.sqlite"), () => day, TargetMethod.Recommended);
        var plan = diary.ReadProfileSettings();
        var initial = diary.ReadBodyProfile();
        day = First.AddDays(1);
        Require(diary.ReviewThreshold == TargetReviewThreshold.Kcal25 &&
            !TargetReviewThreshold.EveryChange.ShouldReview(2000, 2000) &&
            TargetReviewThreshold.EveryChange.ShouldReview(2000, 2001) &&
            !TargetReviewThreshold.Kcal25.ShouldReview(null, 2100) &&
            !TargetReviewThreshold.Kcal25.ShouldReview(2000, null) &&
            !TargetReviewThreshold.Kcal25.ShouldReview(2000, 2024) &&
            TargetReviewThreshold.Kcal25.ShouldReview(2000, 1975) &&
            !TargetReviewThreshold.Kcal50.ShouldReview(2000, 1951) &&
            TargetReviewThreshold.Kcal50.ShouldReview(2000, 2050),
            "Review thresholds are inclusive in either direction and require two different calorie values.");

        Require(diary.SaveWeight(new(day, 79, WeightUnit.Kilograms), out var small) is null &&
            small is { Goal: WeightGoal.Maintain, FirstName: "Sam", After.Current.Amount: 79 } &&
            small.Before == initial && small.After == diary.ReadBodyProfile() &&
            diary.ReadProfileSettings() == plan, "A small change still provides updated measurements.");
        var review = diary.SaveWeight(new(day, 78.4, WeightUnit.Kilograms), out var changed);
        Require(review is not null && changed is not null && review.PreviousBody == changed.Before &&
            review.Body == changed.After && changed.Before.Current?.Amount == 79 &&
            review.Proposed.Calories == plan.Targets.Calories - 25 && diary.ReadTargets() == plan.Targets,
            "Small changes accumulate against the saved plan, with the last check-in as the previous BMI basis.");
        diary.ReviewThreshold = TargetReviewThreshold.Kcal50;
        Require(diary.SaveWeight(new(day, 83.2, WeightUnit.Kilograms)) is null &&
            diary.SaveWeight(new(day, 83.25, WeightUnit.Kilograms))?.Proposed.Calories == plan.Targets.Calories + 50,
            "Raising the threshold suppresses a 49 kcal change and offers review at 50.");
        double pounds = new WeightCheckIn(day, 83.25, WeightUnit.Kilograms).AmountIn(WeightUnit.Pounds);
        Require(diary.SaveWeight(new(day, pounds, WeightUnit.Pounds), out var equivalent) is null && equivalent is null &&
            diary.SaveWeight(new(First, 70, WeightUnit.Kilograms), out var older) is null && older is null &&
            diary.SaveWeight(new(day.AddDays(1), 71, WeightUnit.Kilograms), out var future) is null && future is null,
            "Unit-only conversions, older entries and future weights do not trigger reviews or celebrations.");
        Console.WriteLine("Android review thresholds passed for cumulative changes, endpoints and measurement snapshots.");
    }

    private static void CheckConfirmedWeight(string folder)
    {
        var day = First;
        var diary = Create(Path.Combine(folder, "connected.sqlite"), () => day, TargetMethod.Customize, split: Split);
        var original = diary.ReadProfileSettings();
        day = First.AddDays(2);
        var weight = new WeightCheckIn(day, 78, WeightUnit.Kilograms);
        Require(diary.TryImportWeight(weight, out var review, out var change) &&
            review is { Reason: TargetChange.ReviewedWeight } && change is not null &&
            review.PreviousBody == change.Before && review.Body == change.After && change.After.Current == weight &&
            review.Proposed == Split.Calculate(review.Proposed.Calories) && diary.ReadProfileSettings() == original,
            "An explicitly saved latest Health Connect weight offers review without changing the linked plan.");
        Require(!diary.TryImportWeight(weight with { Amount = 76 }, out var duplicate, out var rejected) &&
            duplicate is null && rejected is null && diary.ReadCheckInDay(day).Weight == weight &&
            diary.TryImportWeight(weight with { Day = First.AddDays(1), Amount = 70 }, out var older, out var changeBack) &&
            older is null && changeBack is null, "Imports never overwrite check-ins or celebrate backfills.");
        var automatic = original with { Adjustment = TargetAdjustmentMode.Automatic };
        diary.SaveProfileSettings(original, automatic);
        day = day.AddDays(1);
        Require(diary.TryImportWeight(new(day, 79, WeightUnit.Kilograms), out var small) && small is null,
            "Automatic mode still respects the review threshold for Health Connect.");
        day = day.AddDays(1);
        Require(diary.TryImportWeight(new(day, 77, WeightUnit.Kilograms), out var offer) &&
            offer is { Reason: TargetChange.ReviewedWeight } && diary.ReadProfileSettings() == automatic &&
            diary.ReadDailyOverview(day, day).TargetUpdate is null && diary.ReadPlanHistory().Count == 1,
            "Automatic mode offers review only for imports and keeps saved targets until accepted.");
        diary.SaveProfileSettings(automatic, automatic with { Adjustment = TargetAdjustmentMode.Fixed });
        day = day.AddDays(1);
        Require(diary.TryImportWeight(new(day, 75, WeightUnit.Kilograms), out var fixedReview, out var fixedChange) &&
            fixedReview is null && fixedChange?.After.Current?.Amount == 75 && diary.ReadTargets() == original.Targets,
            "Fixed targets permit weight feedback without changing targets or prompting for review.");
        Console.WriteLine("Android confirmed weight import passed for review, duplicate handling and target preferences.");
    }

    private static void CheckAutomatic(string folder)
    {
        var day = First;
        var path = Path.Combine(folder, "automatic.sqlite");
        var diary = Create(path, () => day, TargetMethod.Customize, split: Split);
        diary.ReviewThreshold = TargetReviewThreshold.Kcal50;
        var original = diary.ReadProfileSettings();
        var automatic = original with { Adjustment = TargetAdjustmentMode.Automatic };
        diary.SaveProfileSettings(original, automatic);
        Require(diary.ReadPlanHistory().Count == 1 && diary.ReadTargets() == original.Targets,
            "Opting in by itself never changes the plan.");
        day = First.AddDays(1);
        Require(diary.SaveWeight(new(day, 78, WeightUnit.Kilograms)) is null, "Automatic avoids a prompt.");
        var notice = diary.ReadDailyOverview(day, day).TargetUpdate!;
        var after = diary.ReadProfileSettings();
        Require(notice.Reason == TargetChange.AutomaticWeight && notice.Day == day && notice.Before == original.Targets &&
            notice.After == after.Targets && notice.After == Split.Calculate(notice.After.Calories) && after.Split == Split &&
            diary.ReadDayWithTargets(First).Targets == original.Targets, "Preserve the custom ratio and yesterday's goals.");
        var pounds = new WeightCheckIn(day, 78, WeightUnit.Kilograms).AmountIn(WeightUnit.Pounds);
        diary.SaveWeight(new(day, pounds, WeightUnit.Pounds));
        diary.SaveWeight(new(First, 72, WeightUnit.Kilograms));
        diary.SaveWaterGoal(2500);
        Require(diary.ReadDailyOverview(day, day).TargetUpdate == notice &&
            diary.ReadPlanHistory()[0].Plan.Reason == TargetChange.AutomaticWeight,
            "Equivalent units, backfills and water edits do not replace the notice or its reason.");
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var copy = new DiaryStore(Path.Combine(folder, "restored.sqlite")) { PlanDay = () => day };
        copy.RestoreAndroidBackup(backup, folder, null);
        Require(copy.ReviewThreshold == TargetReviewThreshold.Kcal25 &&
            backup.Summary.HasTargetUpdate && backup.Summary.Adjustment == TargetAdjustmentMode.Automatic &&
            copy.ReadProfileSettings() == diary.ReadProfileSettings() && copy.ReadPlanHistory().SequenceEqual(diary.ReadPlanHistory()) &&
            copy.ReadDailyOverview(day, day).TargetUpdate == notice, "Full backup retains update preferences, reason and undo.");
        day = day.AddDays(1);
        Require(copy.ResolveTargetNotice(notice.Id, true) && !copy.ResolveTargetNotice(notice.Id, true) &&
            copy.ReadProfileSettings() == automatic with { WaterGoal = 2500 } &&
            copy.ReadBodyProfile().Current!.Amount == pounds && copy.ReadPlanHistory()[0].Plan.Reason == TargetChange.Undo &&
            copy.ReadDayWithTargets(day.AddDays(-1)).Targets == notice.After &&
            copy.ReadDailyOverview(day, day).TargetUpdate is null, "Undo once from today without touching weight or water.");
        var savedPlan = copy.ReadProfileSettings();
        Require(savedPlan.Mode == TargetAdjustmentMode.Automatic &&
            copy.TryImportWeight(new(day, 77, WeightUnit.Kilograms)) &&
            copy.ReadBodyProfile().Current?.Day == day && copy.ReadProfileSettings() == savedPlan &&
            copy.ReadDailyOverview(day, day).TargetUpdate is null,
            "A confirmed Health Connect import leaves the plan intact even with automatic adjustments enabled.");
        diary.SaveWeight(new(day, 77, WeightUnit.Kilograms));
        var latest = diary.ReadDailyOverview(day, day).TargetUpdate!;
        Require(!diary.ResolveTargetNotice(notice.Id, true) && !diary.ResolveTargetNotice(notice.Id, false) &&
            latest.Before == notice.After && diary.ResolveTargetNotice(latest.Id, false) && diary.ReadTargets() == latest.After &&
            diary.ReadDailyOverview(day, day).TargetUpdate is null, "Dismiss only the current update and keep targets.");
        Console.WriteLine("Android automatic target changes passed for linked percentages, units, undo, dismissal and restored history.");
    }

    private static void CheckProfile(string folder)
    {
        var day = First;
        var diary = Create(Path.Combine(folder, "profile.sqlite"), () => day, TargetMethod.Recommended, TargetAdjustmentMode.Automatic);
        day = day.AddDays(1);
        var current = diary.ReadProfileSettings();
        var body = diary.ReadBodyProfile().Settings;
        var units = body with { HeightUnit = HeightUnit.FeetAndInches, WeightUnit = WeightUnit.Pounds };
        diary.SaveBodyProfile(body, units, null);
        diary.SaveProfileSettings(current, current with { Goals = current.Goals with { FirstName = "S" } });
        Require(diary.ReadPlanHistory().Count == 1 && diary.ReadDailyOverview(day, day).TargetUpdate is null,
            "Name or measurement unit alone must not cause a change.");
        diary.SaveBodyProfile(units, units with { HeightCm = 182 }, null);
        CheckEstimate();
        var taller = diary.ReadBodyProfile().Settings;
        diary.SaveBodyProfile(taller, taller with { Sex = BodySex.Female }, null);
        CheckEstimate();
        EditGoals(g => g with { Age = 45 });
        EditGoals(g => g with { Activity = ActivityLevel.Active });
        EditGoals(g => g with { Goal = WeightGoal.Gain });
        var eligible = diary.ReadProfileSettings();
        diary.SaveProfileSettings(eligible, eligible with { Goals = eligible.Goals with { Age = 17 } });
        diary.SaveWeight(new(day, 83, WeightUnit.Kilograms));
        Require(diary.ReadTargets() == eligible.Targets, "No estimate outside the existing age limits.");
        var younger = diary.ReadProfileSettings();
        var protectedPlan = eligible with { Advisor = eligible.Advisor with { Kidney = new(true, 500, 700, 55) } };
        diary.SaveProfileSettings(younger, protectedPlan);
        diary.SaveWeight(new(day, 82, WeightUnit.Kilograms));
        Require(diary.ReadTargets() == eligible.Targets, "No automatic change for kidney care.");
        diary.SaveHealthAdvisorSettings(new(default, default, Care: new(CareCondition.Pku, null, null, null, default)));
        diary.SaveWeight(new(day, 81, WeightUnit.Kilograms));
        Require(diary.ReadTargets() == eligible.Targets, "No automatic change for PKU.");
        Console.WriteLine("Android profile recalculation passed for age, activity, weight goal, height, sex and care plan safeguards.");

        void EditGoals(Func<PersonalGoals, PersonalGoals> edit)
        {
            var saved = diary.ReadProfileSettings();
            diary.SaveProfileSettings(saved, saved with { Goals = edit(saved.Goals) });
            CheckEstimate();
        }
        void CheckEstimate()
        {
            var (saved, measurements) = diary.ReadProfile();
            var notice = diary.ReadDailyOverview(day, day).TargetUpdate!;
            Require(notice.Reason == TargetChange.AutomaticProfile && notice.Day == day &&
                saved.Targets == EnergyEstimate.Calculate(saved.Goals, measurements, saved.Advisor, out _)!.Targets &&
                saved.Targets == notice.After && diary.ResolveTargetNotice(notice.Id, false), "Apply current profile answers.");
        }
    }

    private static void CheckOverrides(string folder)
    {
        var day = First;
        var diary = Create(Path.Combine(folder, "manual.sqlite"), () => day, TargetMethod.Manual);
        var manual = diary.ReadProfileSettings();
        day = day.AddDays(1);
        Require(manual.Mode == TargetAdjustmentMode.Fixed && diary.SaveWeight(new(day, 79, WeightUnit.Kilograms)) is null &&
            diary.ReadProfileSettings() == manual, "Manual plans stay fixed by default.");
        diary.SaveProfileSettings(manual, manual with { Adjustment = TargetAdjustmentMode.Automatic });
        diary.SaveWeight(new(day, 78, WeightUnit.Kilograms));
        var updated = diary.ReadProfileSettings();
        var notice = diary.ReadDailyOverview(day, day).TargetUpdate!;
        Require(updated.Targets != manual.Targets && updated.Targets with { Calories = manual.Targets.Calories } == manual.Targets,
            "Opted-in manual plans preserve fixed gram values.");
        var edited = updated with { Targets = updated.Targets with { Calories = 2170 } };
        diary.SaveProfileSettings(updated, edited);
        Require(!diary.ResolveTargetNotice(notice.Id, true) && diary.ReadTargets() == edited.Targets,
            "An old undo cannot overwrite a newer manual target.");
        diary.Import(new WindowsBackup([], new DiaryTargets(2000, null, null, null)), useTargets: true);
        diary.SaveWeight(new(day, 76, WeightUnit.Kilograms));
        Require(diary.ReadProfileSettings().Mode == TargetAdjustmentMode.Fixed && diary.ReadTargets().Calories == 2000 &&
            diary.ReadPlanHistory()[0].Plan.Reason == TargetChange.Imported, "Windows absolute imports disable automatic adjustment.");
        Console.WriteLine("Android manual target overrides, standalone grams and Windows target import passed.");
    }

    private static void CheckFailures(string folder)
    {
        var path = Path.Combine(folder, "invalid.sqlite");
        var day = First;
        var diary = Create(path, () => day, TargetMethod.Recommended, TargetAdjustmentMode.Automatic);
        var previous = diary.ReadProfile();
        day = day.AddDays(1);
        Execute("CREATE TRIGGER abort_notice BEFORE INSERT ON settings WHEN NEW.key='target_notice' BEGIN SELECT RAISE(ABORT, 'test'); END;");
        try
        {
            diary.SaveWeight(new(day, 77, WeightUnit.Kilograms));
            throw new Exception("The notice trigger did not abort.");
        }
        catch (SqliteException) { }
        Require(previous == diary.ReadProfile() && diary.ReadPlanHistory().Count == 1, "All automatic writes roll back together.");
        Execute("DROP TRIGGER abort_notice;");
        diary.SaveWeight(new(day, 77, WeightUnit.Kilograms));
        Execute("UPDATE settings SET value = 99 WHERE key='target_adjustment';");
        Reject();
        Execute("UPDATE settings SET value = 1 WHERE key='target_adjustment'; UPDATE settings SET value = '{bad' WHERE key='target_notice';");
        Reject();
        Console.WriteLine("Android target change rollback and malformed backup rejection passed.");

        void Execute(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        void Reject()
        {
            try
            {
                using var stream = new MemoryStream();
                diary.ExportBackup(stream, folder, DateTimeOffset.UnixEpoch);
                stream.Position = 0;
                using var bad = DiaryStore.PrepareAndroidBackup(stream, folder);
                throw new Exception("A damaged adjustment was accepted.");
            }
            catch (InvalidDataException) { }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
