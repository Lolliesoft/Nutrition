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
        Check(PremiumFeatures.ScanDestination(EntryDestination.Diary) == PremiumFeature.Barcode &&
            PremiumFeatures.OpenMeal(EntryDestination.Diary, resume: true, fromSaved: false) == PremiumFeature.Barcode,
            "Resuming an unfinished diary scan requires barcode access.");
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
            "0|1", $"{now.UtcTicks}|102", $"{now.UtcTicks}|0", $"{DateTime.MaxValue.Ticks}|1" })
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
        for (int i = 0; i <= 100; i++)
        {
            var local = now.AddDays(i).ToOffset(TimeSpan.FromHours(i % 2 == 0 ? -8 : 13));
            var state = PremiumStatus.Resolve(storedTrial, local, null);
            int day = i + 1;
            Check(state.IsTrial == (day <= 10) && state.TrialDay == day && (state.Mode == PremiumMode.LastDay) == (day == 10)
                && (day > 10 || state.Heading.Contains($"Day {day} of 10")), "Use elapsed hours, independent of local time zone.");
            int next = new[] {11, 31, 51, 101}.FirstOrDefault(d => d > day);
            Check(state.AccessStage == (day <= 10 ? 1 : day <= 30 ? 2 : day <= 50 ? 3 : day <= 100 ? 4 : 5)
                && (state.NextChange?.LockDay ?? 0) == next && state.DaysLeft == Math.Max(0, next - day),
                $"Wrong next boundary on day {day}.");
            if (state.NextChange is { } change)
                Check(state.ChangeTime(change) == now.AddDays(next - 1), $"Wrong local time conversion for day {day}.");
            bool countdown = day is <= 10 or >= 21 and <= 30 or >= 41 and <= 50 or >= 91 and <= 100;
            Check(state.Countdown == countdown && state.MonthlyOffer == (countdown || day is 11 or 31 or 51 or 101),
                $"Wrong promotion on day {day}.");
            var updated = storedTrial.Advance(local);
            Check(LocalTrial.Decode(updated.Encode()) == updated && updated.Advance(now).Day == i + 1,
                "Restart or setting the clock back cannot subtract an observed trial day.");
            storedTrial = LocalTrial.Decode(updated.Encode())!.Value;
            foreach (var feature in features)
            {
                int lockDay = feature switch
                {
                    PremiumFeature.ExportAndroid or PremiumFeature.ImportAndroid or PremiumFeature.Transfer => 1,
                    PremiumFeature.Barcode or PremiumFeature.MedicationScanner => 31,
                    PremiumFeature.Activity => 51,
                    PremiumFeature.Diary or PremiumFeature.RestoreWindows => 101,
                    _ => 11
                };
                Check(state.Allows(feature) == (day < lockDay), $"Wrong day {day} access for {feature}.");
                Check(At(local.AddDays(1).AddTicks(-1)).Allows(feature) == (day < lockDay),
                    $"Access changed early on day {day} for {feature}.");
                if (feature is PremiumFeature.ExportAndroid or PremiumFeature.ImportAndroid or PremiumFeature.RestoreWindows)
                    Check(PremiumFeatures.SettingsFeature(feature.Name()) == feature, "Settings backup mismatch.");
            }
        }
        var oldBuild = LocalTrial.Decode($"{now.UtcTicks}|11");
        Check(oldBuild.HasValue && PremiumStatus.Resolve(oldBuild, now, null).TrialDay == 11 &&
            PremiumStatus.Resolve(oldBuild, now.AddDays(50), null).TrialDay == 51, "Upgrade kept the original start.");
        Check(At(trial.End).Mode == PremiumMode.Free && At(trial.End).Allows(PremiumFeature.Diary)
            && !At(trial.End).Allows(PremiumFeature.Progress), "Trial expiry keeps the basic diary.");
        Check(!features.Any(At(now.AddYears(1)).Allows) && !features.Any(PremiumStatus.Resolve(storedTrial, now, null).Allows),
            "Day 101 persists across restarts, long absences and clock rollback.");
        Check(PremiumFeatures.SettingsFeature("Saved meals") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Meal planner") == PremiumFeature.Meals &&
              PremiumFeatures.SettingsFeature("Pantry") == PremiumFeature.Pantry &&
              PremiumFeatures.SettingsFeature("Activities") == PremiumFeature.Activity &&
              PremiumFeatures.SettingsFeature("Copy day") == PremiumFeature.Diary &&
              PremiumFeatures.SettingsFeature("Export diary to Windows") == PremiumFeature.Transfer &&
              PremiumFeatures.SettingsFeature("Encrypted diary transfer") == PremiumFeature.Transfer &&
              PremiumFeatures.SettingsFeature("Help Centre") == null, "Settings access mismatch.");
        Check(PremiumPricing.Regular == 8.99m && PremiumPricing.Offer == 7.99m && PremiumPricing.Annual == 49.99m
            && PremiumPricing.Saving(PremiumPricing.Offer, PremiumPricing.Regular) == 11
            && PremiumPricing.Saving(PremiumPricing.Annual, 12 * PremiumPricing.Regular) == 54
            && PremiumPricing.Saving(PremiumPricing.Annual, 12 * PremiumPricing.Offer) == 48
            && PremiumPricing.Usd(12 * PremiumPricing.Regular - PremiumPricing.Annual) == "$57.89", "USD plan comparison.");

        foreach (var plan in Enum.GetValues<PremiumPlan>())
        {
            var end = plan == PremiumPlan.Monthly ? now.AddMonths(1) : now.AddYears(1);
            var purchase = new VerifiedPeriod(plan, now, end, true);
            var state = At(now, purchase);
            Check(state.IsPaid && !state.IsTrial && features.All(state.Allows) && state.PaidUntil == end,
                "An early verified purchase unlocks backups immediately.");
            Check(At(end, purchase).Mode == PremiumMode.Expired && !At(end, purchase).IsPaid && !At(end, purchase).Allows(PremiumFeature.Transfer),
                "No local renewal beyond the verified term.");
            Check(At(end, purchase with { End = end.AddMonths(1) }).IsPaid,
                "A new verified period can extend access.");
            var latePurchase = At(now.AddYears(1), purchase with { End = now.AddYears(2) });
            Check(latePurchase.AccessStage == 0 && !latePurchase.Countdown && !latePurchase.MonthlyOffer &&
                features.All(latePurchase.Allows), "Paid access overrides read-only mode.");
            var canceled = purchase with { Renews = false };
            var last = At(end.AddTicks(-1), canceled);
            Check(last.Mode == PremiumMode.Canceled && features.All(last.Allows),
                "Canceled memberships last through their paid term.");
            Check(At(end, canceled).Mode == PremiumMode.Expired && features.All(f => At(end, canceled).Allows(f) == At(end).Allows(f)),
                "Access ends at paid expiry.");
            Check(At(now.AddDays(2), canceled with { End = now.AddDays(1) }).Mode == PremiumMode.Expired,
                "An ended paid term never restarts a trial.");
            Check(!At(now, purchase with { Start = now.AddDays(1) }).IsPaid &&
                !At(now, purchase with { End = now }).IsPaid && !At(now, purchase with { Plan = (PremiumPlan)99 }).IsPaid,
                "Future and invalid periods never grant paid access.");
        }
        Console.WriteLine("Android Premium passed for 101 days, 15 features, offers, backup access, clocks, restart, old receipts, expiry and verified periods.");
    }
}
