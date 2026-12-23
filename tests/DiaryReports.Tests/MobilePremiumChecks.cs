using CalorieContext.Mobile;

internal static class MobilePremiumChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var now = new DateTimeOffset(2028, 1, 31, 23, 45, 0, TimeSpan.Zero);
        var features = Enum.GetValues<PremiumFeature>();
        PremiumSimulation blank = default;
        var unlocked = blank.At(now);
        Check(unlocked.Mode == PremiumMode.Unlocked && !unlocked.IsPaid && !unlocked.IsTrial &&
            features.All(unlocked.Allows) && blank.Restore(now) == null, "Default APK must have access without a purchase.");
        foreach (var input in new[] { null, "", "broken", "1|Trial|Annual|-1|Unlocked|Annual|0",
            "1|Active|Monthly|0|Active|Monthly|0", "1|Canceled|bogus|2|Active|Monthly|0" })
            Check(PremiumSimulation.Decode(input) == blank, "Invalid test state must reset to the development default.");

        var trial = blank.Select(PremiumMode.Trial, PremiumPlan.Annual, now);
        Check(trial.At(now).TrialDay == 1 && trial.At(now).TrialEnds == now.AddDays(10), "Start a full ten-day trial.");
        for (int i = 0; i < 10; i++)
        {
            var state = PremiumSimulation.Decode(trial.Encode()).At(now.AddDays(i).ToOffset(TimeSpan.FromHours(-8)));
            Check(state.IsTrial && state.TrialDay == i + 1 && (state.Mode == PremiumMode.LastDay) == (i == 9),
                "Use elapsed UTC hours, independent of selected diary date and local time zone.");
            foreach (var feature in features)
            {
                bool backup = feature is PremiumFeature.ExportAndroid or PremiumFeature.ImportAndroid;
                Check(state.Allows(feature) != backup, $"Wrong trial access for {feature}.");
                if (backup) Check(PremiumFeatures.SettingsFeature(feature.Name()) == feature, "Settings backup mismatch.");
            }
        }
        Check(PremiumFeatures.SettingsFeature("Restore Windows backup") == PremiumFeature.RestoreWindows &&
              trial.At(now.AddDays(10).AddTicks(-1)).Allows(PremiumFeature.RestoreWindows),
            "Windows restore is available until the last instant of the trial.");
        Check(trial.At(now.AddDays(10).AddTicks(-1)).IsTrial && trial.At(now.AddDays(10)).Mode == PremiumMode.Free &&
            !features.Any(trial.At(now.AddDays(10)).Allows), "Expire at the 240-hour boundary.");
        Check(blank.Select(PremiumMode.LastDay, PremiumPlan.Monthly, now).At(now).TrialDay == 10, "Last day fixture.");
        Check(PremiumFeatures.SettingsFeature("Saved meals") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Meal planner") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Pantry") == PremiumFeature.Pantry &&
              PremiumFeatures.SettingsFeature("Activities") == null && PremiumFeatures.SettingsFeature("Copy day") == null &&
              PremiumFeatures.SettingsFeature("Export diary to Windows") == null, "Restrict only the intended Settings actions.");
        foreach (var mode in Enum.GetValues<PremiumMode>())
        foreach (var plan in Enum.GetValues<PremiumPlan>())
        {
            var scenario = blank.Select(mode, plan, now);
            Check(PremiumSimulation.Decode(scenario.Encode()) == scenario, $"Persist {plan} {mode}.");
            Check(scenario.At(now).Mode == mode, $"Simulator selected {mode}.");
        }
        foreach (var plan in Enum.GetValues<PremiumPlan>())
        {
            var end = plan == PremiumPlan.Monthly ? now.AddMonths(1) : now.AddYears(1);
            var purchase = trial.Select(PremiumMode.Active, plan, now);
            var state = purchase.At(now);
            Check(state.IsPaid && !state.IsTrial && features.All(state.Allows) && state.PaidUntil == end,
                "Early purchase unlocks backups immediately.");
            Check(purchase.At(end).PaidUntil == (plan == PremiumPlan.Monthly ? now.AddMonths(2) : now.AddYears(2)),
                "Renew on the original billing date, including after a short month.");
            var canceled = purchase.Cancel(now.AddHours(2));
            Check(canceled.At(end.AddTicks(-1)).Mode == PremiumMode.Canceled && features.All(canceled.At(end.AddTicks(-1)).Allows),
                "Canceled subscriptions last through their paid term.");
            Check(canceled.At(end).Mode == PremiumMode.Expired && !features.Any(canceled.At(end).Allows),
                "Access ends at paid expiry, without restarting the trial.");
            var fresh = canceled.Select(PremiumMode.Free, PremiumPlan.Annual, now);
            Check(fresh.Restore(now) == canceled && fresh.Restore(end) == null &&
                fresh.Select(PremiumMode.Expired, plan, now).Restore(now) == null, "Restore only a valid test purchase.");
        }
        Console.WriteLine("Android Premium development default, trial, gates, restore, renewal and cancellation passed.");
    }
}
