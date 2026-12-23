using System.Globalization;
using CalorieContext.Mobile;
using Microsoft.Data.Sqlite;

internal static class MobileProfileChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("CalorieContext-mobile-profile-");
        try
        {
            CheckTargetEdits(Path.Combine(folder.FullName, "diary.sqlite"));
            CheckGuidedProfileSave(Path.Combine(folder.FullName, "setup.sqlite"));
            CheckMeasurements(folder.FullName);
            CheckEnergyEstimates();
            CheckProfileMetrics();
            CheckPersonalGoals(folder.FullName);
            CheckTargetChoices(folder.FullName);
            CheckTargetParsing();
            Console.WriteLine("Android Profile checks passed for imported targets, individual edits, and atomic guided setup saves.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    private static void CheckTargetEdits(string path)
    {
        var diary = new DiaryStore(path);
        Require(diary.ReadTargets() == default, "A new profile has optional daily targets.");

        var day = new DateOnly(2026, 12, 4);
        var entry = new DiaryEntry(0, day, "Lunch", "Imported lunch", null, null, new Nutrition(210, 15, 20, 8));
        var imported = new DiaryTargets(2000, 120, 245, 60);
        diary.Import(new WindowsBackup([new("profile fixture", entry)], imported), useTargets: true);
        var advisor = new HealthAdvisorSettings(new(true, 1800), new(false, 18));
        diary.SaveHealthAdvisorSettings(advisor);

        var original = diary.ReadTargets();
        Require(original == imported, "The editor opens with the imported daily targets.");
        var anotherConnection = new DiaryStore(path);
        anotherConnection.Import(new WindowsBackup([], new DiaryTargets(null, null, 250, null)), useTargets: true);
        diary.SaveTargetEdits(original, original with { Calories = 2150.25, Protein = null });
        var edited = new DiaryTargets(2150.25, null, 250, 60);
        Require(anotherConnection.ReadTargets() == edited && anotherConnection.ReadHealthAdvisorSettings() == advisor,
            "Saving edits clears blanked targets and preserves other targets and Health Advisor settings.");

        Execute(path, """
            CREATE TRIGGER reject_fat_setting BEFORE UPDATE ON settings WHEN NEW.key = 'fat_target'
                BEGIN SELECT RAISE(ABORT, 'Test target write failure'); END;
            """);
        try
        {
            diary.SaveTargetEdits(edited, edited with { Calories = 1950, Carbs = null, Fat = 55 });
            throw new InvalidOperationException("A failed target update should report a storage error.");
        }
        catch (SqliteException) { }
        Require(anotherConnection.ReadTargets() == edited, "A failed save rolls back both target updates and clears.");

        Execute(path, "DROP TRIGGER reject_fat_setting;");
        diary.SaveTargetEdits(edited, default);
        var snapshot = anotherConnection.ReadDayWithTargets(day);
        Require(snapshot.Targets == default && anotherConnection.ReadHealthAdvisorSettings() == advisor
            && snapshot.Entries.Single().Name == entry.Name, "Clearing targets leaves the diary and advisor settings intact.");
    }

    private static void CheckGuidedProfileSave(string path)
    {
        var diary = new DiaryStore(path);
        Require(diary.ReadProfileSettings() == default, "A new guided setup starts with optional targets and disabled checks.");

        var original = new ProfileSettings(new(2000, 120, 245, 60), new(new(true, 350), new(false, 18)));
        diary.Import(new WindowsBackup([], original.Targets), useTargets: true);
        diary.SaveHealthAdvisorSettings(original.Advisor);
        Require(diary.ReadProfileSettings() == original, "Guided setup loads imported targets and saved advisor preferences together.");

        var draft = new ProfileSettings(original.Targets with { Calories = 2150.25, Protein = null },
            new(original.Advisor.Sodium with { Enabled = false }, new(true, null), new(true, null)));
        var anotherConnection = new DiaryStore(path);
        var latest = new ProfileSettings(original.Targets with { Carbs = 250 },
            original.Advisor with { Sodium = new(true, 450), MealCarbs = new(false, 47.5) });
        anotherConnection.Import(new WindowsBackup([], new DiaryTargets(null, null, 250, null)), useTargets: true);
        anotherConnection.SaveHealthAdvisorSettings(latest.Advisor);
        Execute(path, """
            CREATE TRIGGER reject_advisor_setting BEFORE UPDATE ON settings WHEN NEW.key = 'health_saturated_fat_target_g'
                BEGIN SELECT RAISE(ABORT, 'Test advisor write failure'); END;
            """);

        try
        {
            diary.SaveProfileSettings(original, draft);
            throw new InvalidOperationException("A failed guided setup save should report a storage error.");
        }
        catch (SqliteException) { }
        Require(anotherConnection.ReadProfileSettings() == latest,
            "A failed advisor write rolls back the daily targets and all advisor edits.");

        Execute(path, "DROP TRIGGER reject_advisor_setting;");
        diary.SaveProfileSettings(original, draft);
        var expected = new ProfileSettings(draft.Targets with { Carbs = 250 },
            draft.Advisor with { Sodium = new(false, 450), MealCarbs = new(true, 47.5) });
        Require(anotherConnection.ReadProfileSettings() == expected,
            "Guided setup saves both groups and preserves fields updated elsewhere without a conflicting edit.");
    }

    private static void CheckMeasurements(string folder)
    {
        var path = Path.Combine(folder, "measurements.sqlite");
        var diary = new DiaryStore(path);
        var day = new DateOnly(2026, 12, 15);
        var original = diary.ReadBodyProfile();
        Require(original.Unit == WeightUnit.Pounds && original.Settings.HeightUnit == HeightUnit.FeetAndInches
            && diary.ReadCheckInDay(day).PreferredUnit == WeightUnit.Pounds, "First-run measurements and weigh-ins use US units.");
        Require(BodyProfile.TryHeight("5", "5.5", out var height) && Math.Abs(height!.Value - 166.37) < 1e-8
            && BodyProfile.TryHeight("6", "", out var whole) && Math.Abs(whole!.Value - 182.88) < 1e-8
            && BodyProfile.TryHeight("", "", out var empty) && empty is null
            && !BodyProfile.TryHeight("5", "12", out _) && !BodyProfile.TryHeight("5.5", "1", out _)
            && !BodyProfile.TryHeight("-2", "6", out _), "Allow fractional inches, whole feet and omitted measurements.");
        var targets = new ProfileSettings(new DiaryTargets(2050, null, null, null), default);
        diary.SaveProfileSettings(default, targets);
        Require(diary.ReadBodyProfile() == original, "Skipping the optional measurements step creates no check-in.");
        var weight = new WeightCheckIn(day, 175, WeightUnit.Pounds);
        var edit = new BodyProfileEdit(original.Settings, original.Settings with
            { HeightCm = height, WeightUnit = WeightUnit.Pounds, Sex = BodySex.Female, TargetKg = 70 }, weight);
        var saved = new ProfileSettings(new(1950, 90, null, null), new(new(true, 1850), default));
        Execute(path, """
            CREATE TRIGGER reject_guided_setup BEFORE INSERT ON settings WHEN NEW.key = 'health_sodium_target_mg'
                BEGIN SELECT RAISE(ABORT, 'Simulated failure after first weight'); END;
            """);
        try
        {
            diary.SaveProfileSettings(targets, saved, edit);
            throw new InvalidOperationException("Expected a failed Health Advisor write.");
        }
        catch (SqliteException) { }
        Require(diary.ReadProfileSettings() == targets && diary.ReadBodyProfile() == original,
            "A failed review save rolls back measurements, targets and the first weigh-in together.");
        Execute(path, "DROP TRIGGER reject_guided_setup;");
        diary.SaveProfileSettings(targets, saved, edit);
        var committed = diary.ReadBodyProfile();
        Require(committed.Current == weight && committed.Settings.HeightText == "5 ft 5.5 in"
            && committed.GoalFraction == 0 && diary.ReadProfileSettings() == saved, "Save once on final review.");
        try
        {
            diary.SaveProfileSettings(saved, targets, edit);
            throw new Exception("Expected stale first weight to be rejected.");
        }
        catch (InvalidOperationException) { }
        Require(diary.ReadProfileSettings() == saved && diary.ReadBodyProfile() == committed, "Protect concurrent profile edits.");
        var metric = committed.Settings with { HeightUnit = HeightUnit.Centimeters, WeightUnit = WeightUnit.Kilograms };
        diary.SaveProfileSettings(saved, saved, new(committed.Settings, metric, null));
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "measurements-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(restored.ReadBodyProfile() == new BodyProfileStatus(metric, weight) &&
            restored.ReadCheckInDay(day.AddDays(1)).PreferredUnit == WeightUnit.Kilograms &&
            restored.ReadProfileSettings() == saved, "Keep metric preferences, height, goal, baseline and latest check-in across restore.");
        Console.WriteLine("Android guided measurements passed for defaults, decimal inches, skip, atomic saves and restored units.");
    }

    private static void CheckEnergyEstimates()
    {
        var goals = new PersonalGoals("Taylor", 40, WeightGoal.Maintain, ActivityLevel.Moderate, true);
        var day = new DateOnly(2026, 12, 15);
        var kg = new WeightCheckIn(day, 80, WeightUnit.Kilograms);
        var body = new BodyProfileStatus(new BodyProfile(180, HeightUnit.Centimeters, WeightUnit.Kilograms, BodySex.Male), kg);
        var estimate = EnergyEstimate.Calculate(goals, body, default, out string reason);
        Require(reason == "" && estimate == new EnergyEstimate(1730, 2682, 1.55, 0, new(2682, 134, 335, 89)),
            "Mifflin–St Jeor, maintenance and the rounded daily macro split.");
        var imperial = new BodyProfileStatus(body.Settings with { HeightUnit = HeightUnit.FeetAndInches, WeightUnit = WeightUnit.Pounds },
            new(day, kg.AmountIn(WeightUnit.Pounds), WeightUnit.Pounds));
        Require(EnergyEstimate.Calculate(goals, imperial, default, out _) == estimate,
            "The displayed units cannot change the estimate.");
        var female = body with { Settings = body.Settings with { Sex = BodySex.Female, TargetKg = 85 } };
        Require(EnergyEstimate.Calculate(goals with { Activity = ActivityLevel.Sedentary, Goal = WeightGoal.Gain },
            female, default, out _) is { Resting: 1564, Maintenance: 1877, Targets.Calories: 2177 },
            "Gain uses current weight, the female constant and the displayed surplus.");
        var loss = goals with { Goal = WeightGoal.Lose };
        var higher = body with { Current = kg with { Amount = 90 }, Settings = body.Settings with { TargetKg = 80 } };
        Require(EnergyEstimate.Calculate(loss, higher, default, out _) is { Resting: 1830, Maintenance: 2837, Targets.Calories: 2537 },
            "Loss subtracts once from maintenance.");
        foreach (var manual in new[] { goals with { Age = 17 }, goals with { Age = 79 }, goals with { Age = null },
            goals with { UseEstimates = false }, goals with { Activity = null }, goals with { Goal = null }, loss })
            Require(EnergyEstimate.Calculate(manual, body, default, out var why) is null && why.Length > 0,
                "Opt-out, incomplete, age and weight safeguards explain manual entry.");
        Require(EnergyEstimate.Calculate(loss, higher with { Settings = higher.Settings with { TargetKg = 100 } }, default, out _) is null
            && EnergyEstimate.Calculate(loss, higher with { Settings = higher.Settings with { TargetKg = 45 } }, default, out _) is null
            && EnergyEstimate.Calculate(goals, body with { Current = null }, default, out _) is null
            && EnergyEstimate.Calculate(goals, body with { Settings = body.Settings with { Sex = null } }, default, out _) is null,
            "Avoid inappropriate or impossible goal suggestions and never infer missing measurements.");
        var kidney = new HealthAdvisorSettings(default, default, Kidney: new(true, null, null, 60));
        var pku = new HealthAdvisorSettings(default, default, Care: new(CareCondition.Pku, null, null, null, default));
        Require(EnergyEstimate.Calculate(goals, body, kidney, out _) is null
            && EnergyEstimate.Calculate(goals, body, pku, out _) is null
            && EnergyEstimate.CareNotice(new(null, 90, null, null), kidney) is not null
            && EnergyEstimate.CareNotice(new(null, 60, null, null), kidney) is null,
            "Specialized plans keep manual targets and a protein maximum produces a specific warning.");
        Console.WriteLine("Android energy estimates passed for both equations, units, activity, goals, macros and manual safeguards.");
    }

    private static void CheckProfileMetrics()
    {
        var goals = new PersonalGoals(null, 40, WeightGoal.Lose, ActivityLevel.Moderate, true);
        var body = new BodyProfileStatus(new BodyProfile(180, Sex: BodySex.Male, TargetKg: 80),
            new WeightCheckIn(new DateOnly(2026, 12, 15), 90, WeightUnit.Kilograms));
        var estimate = EnergyEstimate.Calculate(goals, body, default, out _)!;
        var bmr = ProfileMetric.Bmr(estimate);
        var maintenance = ProfileMetric.Maintenance(estimate);
        Require(bmr.Amount == $"{1830:N0} kcal/day" && bmr.Explanation.Contains(bmr.Amount)
            && maintenance.Amount == $"{2837:N0} kcal/day" && maintenance.Explanation.Contains(maintenance.Amount)
            && maintenance.Explanation.Contains(estimate.Factor.ToString("0.###"))
            && estimate.GoalStep.Contains("300 kcal/day"),
            "Profile help uses the resting and maintenance estimates before the separate goal adjustment.");
        var changed = body with { Current = body.Current! with { Amount = 85 } };
        var next = EnergyEstimate.Calculate(goals, changed, default, out _)!;
        Require(ProfileMetric.Bmr(next).Amount != bmr.Amount && ProfileMetric.Maintenance(next).Amount != maintenance.Amount
            && ProfileMetric.Bmi(changed).Amount != ProfileMetric.Bmi(body).Amount
            && ProfileMetric.Bmi(changed).Explanation.Contains(changed.Bmi!.Value.ToString("0.0")),
            "A new weight refreshes both estimates and the BMI explanation.");
        var missing = ProfileMetric.Bmi(body with { Current = null });
        Require(missing.Amount == "—" && missing.Explanation.Contains("current weight")
            && ProfileMetric.Bmi(body with { Settings = new() }).Explanation.Contains("Add your height"),
            "BMI help identifies missing measurements without assuming a value.");
    }

    private static void CheckPersonalGoals(string folder)
    {
        string path = Path.Combine(folder, "personal.sqlite");
        var diary = new DiaryStore(path);
        Require(!diary.DatabaseExists, "Checking first launch must not initialize a new diary.");
        var before = diary.ReadProfileSettings();
        var body = diary.ReadBodyProfile();
        Require(before == default && diary.DatabaseExists, "Upgrades can distinguish an existing empty diary.");
        var first = new WeightCheckIn(new DateOnly(2026, 12, 15), 80, WeightUnit.Kilograms);
        var edit = new BodyProfileEdit(body.Settings,
            new BodyProfile(180, HeightUnit.Centimeters, WeightUnit.Kilograms, BodySex.Male), first);
        var goals = new PersonalGoals("Zoë", 40, WeightGoal.Maintain, ActivityLevel.Moderate, true);
        var after = new ProfileSettings(new(2682, 134, 335, 89), default, goals, 2150);
        Execute(path, """
            CREATE TRIGGER fail_setup BEFORE INSERT ON settings WHEN NEW.key = 'body_profile'
                BEGIN SELECT RAISE(ABORT, 'After preferences and check-in'); END;
            """);
        try
        {
            diary.SaveProfileSettings(before, after, edit, body);
            throw new Exception("A failed last write should throw.");
        }
        catch (SqliteException) { }
        Require(diary.ReadProfileSettings() == before && diary.ReadBodyProfile() == body && !diary.HasBackupData(),
            "Cancel the entire first save on failure, including water and personal goals.");
        Execute(path, "DROP TRIGGER fail_setup;");
        diary.SaveProfileSettings(before, after, edit, body);
        var reopened = new DiaryStore(path);
        Require(reopened.ReadProfileSettings() == after && reopened.ReadWaterDay(first.Day).Goal == 2150
            && reopened.ReadBodyProfile().Current == first, "Opening a saved plan restores goals and a single check-in.");
        using var stream = new MemoryStream();
        diary.ExportBackup(stream, folder, DateTimeOffset.UnixEpoch);
        stream.Position = 0;
        using var prepared = DiaryStore.PrepareAndroidBackup(stream, folder);
        var restored = new DiaryStore(Path.Combine(folder, "personal-restored.sqlite"));
        restored.RestoreAndroidBackup(prepared, folder, saveRecovery: null);
        Require(prepared.Summary.HasPersonalGoals && restored.ReadProfileSettings() == after
            && restored.ReadBodyProfile() == reopened.ReadBodyProfile(), "Android backup round-trip of the entire guided plan.");
        var basis = reopened.ReadBodyProfile();
        reopened.SaveWeight(first with { Amount = 81 });
        try
        {
            diary.SaveProfileSettings(after, after with { Targets = new(2200, null, null, null) }, null, basis);
            throw new Exception("A stale estimate should not overwrite current data.");
        }
        catch (InvalidOperationException) { }
        Require(reopened.ReadProfileSettings() == after, "Concurrent check-ins invalidate the estimate.");
        reopened.SaveWaterGoal(2400);
        diary.SaveProfileSettings(after, after with { Goals = default });
        Require(reopened.ReadProfileSettings() == after with { Goals = default, WaterGoal = 2400 },
            "Clearing personal details preserves a separately updated goal.");
        Execute(path, """INSERT INTO settings (key, value) VALUES ('personal_goals', '{"Age":900}');""");
        try
        {
            diary.ReadProfileSettings();
            throw new Exception("Invalid stored goals should be rejected.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("Android personal goals passed for setup rollback, first check-in, water, stale estimates and backup.");
    }

    private static void CheckTargetChoices(string folder)
    {
        var path = Path.Combine(folder, "target-choices.sqlite");
        var diary = new DiaryStore(path);
        var imported = new DiaryTargets(2165.5, 115.25, null, 80);
        diary.SaveTargetEdits(default, imported);
        diary.SaveWaterGoal(2300);
        var originalBody = diary.ReadBodyProfile();
        var first = new WeightCheckIn(new DateOnly(2026, 12, 15), 80, WeightUnit.Kilograms);
        var body = new BodyProfileEdit(originalBody.Settings,
            new BodyProfile(180, HeightUnit.Centimeters, WeightUnit.Kilograms, BodySex.Male), first);
        var blank = diary.ReadProfileSettings();
        diary.SaveProfileSettings(blank, blank, body);
        // Literal v0.7.83 data must keep the old opt-in without guessing the origin of its targets.
        Execute(path, """
            INSERT INTO settings (key, value) VALUES ('personal_goals',
                '{"FirstName":"Taylor","Age":40,"Goal":0,"Activity":2,"UseEstimates":true}');
            """);
        var before = diary.ReadProfileSettings();
        var basis = diary.ReadBodyProfile();
        Require(before.Goals is { Method: null, UseEstimates: true } && before.Targets == imported,
            "Legacy opt-in is compatible and never selects a new method.");
        var options = new TargetPlanOptions(before, basis, before.Targets);
        var recommended = options.Start(TargetMethod.Recommended);
        var customize = options.Start(TargetMethod.Customize);
        var custom = customize with { Targets = customize.Targets with { Calories = 2300, Fat = 72.5 } };
        var manual = new TargetPlanOptions(custom, basis, imported).Start(TargetMethod.Manual);
        Require(recommended.Goals is { Method: TargetMethod.Recommended, UseEstimates: true }
            && recommended.Targets == options.Estimate?.Targets && recommended.Targets != imported
            && customize.Goals is { Method: TargetMethod.Customize, UseEstimates: true }
            && customize.Targets == recommended.Targets && custom.Targets.Protein == recommended.Targets.Protein,
            "Recommended provides the calculated targets and Customize starts from the same values.");
        Require(manual.Targets == imported && manual.Goals is { Method: TargetMethod.Manual, UseEstimates: false }
            && manual.WaterGoal == 2300 && diary.ReadProfileSettings() == before,
            "Switching to Manual keeps the original decimals and blanks. Previewing does not write anything.");
        var incomplete = before with { Goals = before.Goals with { Activity = null } };
        var prompt = new TargetPlanOptions(incomplete, basis, imported).UnavailableReason;
        Require(prompt.Contains("activity level") && !prompt.Contains("height") && !prompt.Contains("weight"),
            "When activity alone is missing the user is not prompted to re-enter known measurements.");
        var clinical = incomplete with { Advisor = new(default, default, Kidney: new(true, null, null, 65)) };
        Require(new TargetPlanOptions(clinical, basis, imported).UnavailableReason.Contains("care team"),
            "Explain a care plan restriction before asking the user for more personal data.");
        foreach (var answers in new[] { before with { Goals = default },
            before with { Advisor = new HealthAdvisorSettings(default, default, Kidney: new(true, null, null, 65)) } })
        {
            var blocked = new TargetPlanOptions(answers, basis, default);
            Require(blocked.Estimate is null && blocked.UnavailableReason.Length > 0
                && blocked.Start(TargetMethod.Manual).Targets == default, "Manual works without an estimate.");
            foreach (var method in new[] { TargetMethod.Recommended, TargetMethod.Customize })
            {
                try
                {
                    blocked.Start(method);
                    throw new Exception("Cannot select an unavailable estimate.");
                }
                catch (InvalidOperationException reason) when (reason.Message == blocked.UnavailableReason) { }
            }
        }
        foreach (var plan in new[] { recommended, manual, custom })
        {
            diary.SaveProfileSettings(diary.ReadProfileSettings(), plan, estimateBasis: plan.Goals.UseEstimates ? basis : null);
            Require(new DiaryStore(path).ReadProfileSettings() == plan, "Keep each confirmed method and its numbers on reopen.");
        }
        using var archive = new MemoryStream();
        diary.ExportBackup(archive, folder, DateTimeOffset.UnixEpoch);
        archive.Position = 0;
        using var backup = DiaryStore.PrepareAndroidBackup(archive, folder);
        var restored = new DiaryStore(Path.Combine(folder, "choice-restored.sqlite"));
        restored.RestoreAndroidBackup(backup, folder, saveRecovery: null);
        Require(restored.ReadProfileSettings() == custom && restored.ReadBodyProfile() == basis,
            "An Android backup retains the method, custom values, water and original measurements.");
        Require(!(custom.Goals with { Method = (TargetMethod)99 }).IsValid
            && !(manual.Goals with { UseEstimates = true }).IsValid, "Reject invalid or contradictory saved methods.");
        Console.WriteLine("Android target choices passed for previews, legacy opt-in, manual fallback, saving and restore.");
    }

    private static void CheckTargetParsing()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Require(DiaryTargets.TryParseOptional("65,75", null, out var parsed) && parsed == 65.75,
                "The target editor accepts the current locale's decimal separator.");
            Require(DiaryTargets.TryParseOptional(" ", 120, out var cleared) && cleared is null,
                "A blank field clears a previously set target.");
            Require(!DiaryTargets.TryParseOptional("0", 120, out _) && !DiaryTargets.TryParseOptional("-1", null, out _),
                "A target must be positive if entered.");
            const double stored = 1e-10;
            Require(DiaryTargets.TryParseOptional(stored.ToString(CultureInfo.CurrentCulture), stored, out var retained) && retained == stored,
                "An unchanged prefilled target keeps its full stored precision.");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static void Execute(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Require(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }
}
