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
        Check(!Enum.IsDefined(typeof(PremiumFeature), "Barcode") &&
            PremiumFeatures.ScanDestination(EntryDestination.Diary) == null &&
            PremiumFeatures.OpenMeal(EntryDestination.Diary, resume: true, fromSaved: false) == null,
            "Barcode lookup, diary logging and resuming unfinished diary scans are always free.");
        Check(PremiumFeatures.ScanDestination(EntryDestination.Draft) == PremiumFeature.Meals &&
            PremiumFeatures.ScanDestination(EntryDestination.Diary, pantry: true) == PremiumFeature.Pantry &&
            PremiumFeatures.ScanDestination(EntryDestination.Diary, ingredient: true) == PremiumFeature.Recipes &&
            PremiumFeatures.OpenMeal(EntryDestination.Diary, resume: false, fromSaved: false) == PremiumFeature.Meals &&
            PremiumFeatures.OpenMeal(EntryDestination.Diary, resume: true, fromSaved: true) == PremiumFeature.Meals &&
            PremiumFeatures.OpenMeal(EntryDestination.Draft, resume: true, fromSaved: false) == PremiumFeature.Meals,
            "Free scans must not unlock Meal Builder, saved meals, plans, recipes or pantry.");
        var included = new PremiumStatus(PremiumMode.Unlocked, PremiumPlan.Annual);
        Check(!included.IsPaid && !included.IsTrial && features.All(included.Allows) &&
            !included.Allows((PremiumFeature)999), "Private editions include known tools without inventing a payment.");
        Check(!features.Any(default(PremiumStatus).Allows), "Uninitialized status must not grant access.");
        foreach (var input in new[] { null, "", "broken", "1|Trial|Annual|-1|Unlocked|Annual|0",
            "1|Active|Monthly|0|Active|Monthly|0", "1|Canceled|bogus|2|Active|Monthly|0",
            "0|1", $"{now.UtcTicks}|12", $"{now.UtcTicks}|0", $"{DateTime.MaxValue.Ticks}|1" })
        {
            var stored = LocalTrial.Decode(input);
            Check(stored == null && !features.Any(PremiumStatus.Resolve(stored, now, null).Allows),
                "Invalid data and old simulated receipts never confer access.");
        }

        var trial = LocalTrial.Start(now.ToOffset(TimeSpan.FromHours(9)));
        PremiumStatus At(DateTimeOffset time, VerifiedPeriod? term = null) => PremiumStatus.Resolve(trial, time, term);
        Check(trial.StartUtc.Offset == TimeSpan.Zero && At(now).TrialDay == 1 && At(now).TrialEnds == now.AddHours(240),
            "Ten complete days from first open.");
        var storedTrial = trial;
        for (int i = 0; i < 10; i++)
        {
            var local = now.AddDays(i).ToOffset(TimeSpan.FromHours(i % 2 == 0 ? -8 : 13));
            var state = PremiumStatus.Resolve(storedTrial, local, null);
            Check(state.IsTrial && state.TrialDay == i + 1 && (state.Mode == PremiumMode.LastDay) == (i == 9)
                && state.Heading.Contains($"Day {i + 1} of 10"), "Use elapsed hours, independent of local time zone.");
            var updated = storedTrial.Advance(local);
            Check(LocalTrial.Decode(updated.Encode()) == updated && updated.Advance(now).Day == i + 1,
                "Restart or setting the clock back cannot subtract an observed trial day.");
            storedTrial = LocalTrial.Decode(updated.Encode())!.Value;
            foreach (var feature in features)
            {
                bool backup = feature is PremiumFeature.ExportAndroid or PremiumFeature.ImportAndroid;
                Check(state.Allows(feature) != backup, $"Wrong trial access for {feature}.");
                if (backup) Check(PremiumFeatures.SettingsFeature(feature.Name()) == feature, "Settings backup mismatch.");
            }
        }
        Check(PremiumFeatures.SettingsFeature("Restore Windows backup") == PremiumFeature.RestoreWindows &&
            At(now.AddDays(10).AddTicks(-1)).Allows(PremiumFeature.RestoreWindows), "Windows restore lasts through day ten.");
        Check(At(trial.End).Mode == PremiumMode.Free && !features.Any(At(trial.End).Allows),
            "Expire at the 240-hour boundary.");
        var ended = LocalTrial.Decode(storedTrial.Advance(trial.End).Encode());
        Check(PremiumStatus.Resolve(ended, now, null).Mode == PremiumMode.Free, "Observed expiry survives a clock rollback.");
        Check(PremiumFeatures.SettingsFeature("Saved meals") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Meal planner") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Pantry") == PremiumFeature.Pantry &&
              PremiumFeatures.SettingsFeature("Activities") == null && PremiumFeatures.SettingsFeature("Copy day") == null &&
              PremiumFeatures.SettingsFeature("Export diary to Windows") == null, "Restrict only the intended Settings actions.");

        foreach (var plan in Enum.GetValues<PremiumPlan>())
        {
            var end = plan == PremiumPlan.Monthly ? now.AddMonths(1) : now.AddYears(1);
            var purchase = new VerifiedPeriod(plan, now, end, true);
            var state = At(now, purchase);
            Check(state.IsPaid && !state.IsTrial && features.All(state.Allows) && state.PaidUntil == end,
                "An early verified purchase unlocks backups immediately.");
            Check(At(end, purchase).Mode == PremiumMode.Expired && !features.Any(At(end, purchase).Allows),
                "No local renewal beyond the verified term.");
            Check(At(end, purchase with { End = end.AddMonths(1) }).IsPaid,
                "A new verified period can extend access.");
            var canceled = purchase with { Renews = false };
            var last = At(end.AddTicks(-1), canceled);
            Check(last.Mode == PremiumMode.Canceled && features.All(last.Allows),
                "Canceled memberships last through their paid term.");
            Check(At(end, canceled).Mode == PremiumMode.Expired && !features.Any(At(end, canceled).Allows),
                "Access ends at paid expiry.");
            Check(At(now.AddDays(2), canceled with { End = now.AddDays(1) }).Mode == PremiumMode.Expired,
                "An ended paid term never restarts a trial.");
            Check(!At(now, purchase with { Start = now.AddDays(1) }).IsPaid &&
                !At(now, purchase with { End = now }).IsPaid && !At(now, purchase with { Plan = (PremiumPlan)99 }).IsPaid,
                "Future and invalid periods never grant paid access.");
        }
        Console.WriteLine("Android Premium passed for ten days, backup access, clocks, restart, old receipts, expiry and verified periods.");
    }
}
