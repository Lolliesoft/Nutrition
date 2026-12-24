using CalorieContext.Mobile;

internal static class MobileGuideChecks
{
    public static void Run()
    {
        static void Check(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException(reason);
        }
        var date = new DateOnly(2026, 12, 29);
        var enrolled = TourProgress.Enrol(date);
        Check(!TourProgress.Decode(null).CanOffer && !TourProgress.Decode("bad").CanOffer &&
            !TourProgress.Decode("9|3|4|3000|1").CanOffer, "Upgrades and invalid progress must not show prompts.");
        var paused = enrolled.Offered().MoveTo(5);
        Check(enrolled.CanOffer && !paused.Visit(date).CanOffer && paused == TourProgress.Decode(paused.Encode()),
            "Offer once and preserve position.");
        var second = paused.Visit(date.AddDays(9));
        Check(second.CanOffer && second.Step == 5 && !second.Offered().Visit(date).CanOffer &&
            !second.Visit(date.AddDays(10)).CanOffer, "Use distinct active days, including after a break.");
        Check(!paused.TurnOff().Visit(date.AddDays(2)).CanOffer &&
            !TourProgress.Decode(paused.TurnOff().Encode()).MoveTo(0).Visit(date.AddDays(1)).CanOffer &&
            !paused.MoveTo(20).Visit(date.AddDays(1)).CanOffer, "Respect skip, manual replay and finish.");
        var guide = DiaryGuide.Lessons;
        Check(guide.Select(l => l.Topic).SequenceEqual(Enum.GetValues<GuideTopic>()) &&
            guide.All(x => x.Where.Length > 5 && x.Action.Length > 4 && x.Try.Length > 30 && x.Tip.Length > 30),
            "All topics need instructions and action.");
        Check(DiaryGuide.CoreCount == 20 && guide[19].Topic == GuideTopic.Backup &&
            TourProgress.Decode("200|1|200|20|0").Finished &&
            !TourProgress.Decode("200|1|200|20|0").Visit(DateOnly.FromDayNumber(201)).CanOffer &&
            !TourProgress.Decode("200|1|200|21|0").CanOffer, "New lessons must not restart the original tour.");
        Check(DiaryGuide.ExtraTours.SelectMany(t => Enumerable.Range(t.Start, t.Count))
                .SequenceEqual(Enumerable.Range(DiaryGuide.CoreCount, guide.Length - DiaryGuide.CoreCount)) &&
            DiaryGuide.ExtraTours.All(t => t.Count > 1 && t.Resume(-1) == t.Start && t.Resume(t.End) == t.End &&
                t.Resume(t.End + 1) == t.Start && DiaryGuide.ExtraFor(t.Start) == t && DiaryGuide.ExtraFor(t.End) == t),
            "Each optional tour has an independent range and rejects positions outside it.");
        Check(guide.Any(l => l.Topic == GuideTopic.Connect && l.Matches("FITBIT  sync")) &&
            guide.Any(l => l.Topic == GuideTopic.Backup && l.Matches("windows ZIP")) &&
            !guide.Any(l => l.Matches("zzzzx")), "Match all words across offline instructions.");
        Check(guide[(int)GuideTopic.Profile].Matches("BMI bmr maintenance") &&
            guide[(int)GuideTopic.Activities].Matches("check in favorite") &&
            guide[(int)GuideTopic.Sources].Matches("compare activity sources") &&
            guide[(int)GuideTopic.Restore].Matches("ccbackup recovery") &&
            guide[(int)GuideTopic.Windows].Matches("windows 10-day trial") &&
            guide[(int)GuideTopic.Budget].Matches("HEALTH CONNECT calorie budget") &&
            guide[(int)GuideTopic.Premium].Matches("Android backup premium"),
            "Users can discover new measurements, activity, trial and recovery instructions by keyword.");
        Check(guide[(int)GuideTopic.Windows].RequiredFeature == PremiumFeature.RestoreWindows &&
            guide[(int)GuideTopic.Barcode].RequiredFeature == PremiumFeature.Barcode &&
            guide[(int)GuideTopic.Barcode].Matches("day 30 scan several") &&
            guide[(int)GuideTopic.Premium].Matches("barcode scanners day 31") &&
            guide[(int)GuideTopic.Transfer].RequiredFeature == PremiumFeature.Transfer &&
            guide[(int)GuideTopic.Progress].RequiredFeature == PremiumFeature.Progress &&
            guide[(int)GuideTopic.Restore].RequiredFeature == PremiumFeature.ImportAndroid &&
            guide[(int)GuideTopic.Backup].RequiredFeature == PremiumFeature.ExportAndroid &&
            guide[(int)GuideTopic.Sources].RequiredFeature == PremiumFeature.Health &&
            guide[(int)GuideTopic.Insights].RequiredFeature == PremiumFeature.Health &&
            guide[(int)GuideTopic.Activities].RequiredFeature == PremiumFeature.Activity &&
            guide[(int)GuideTopic.Storage].RequiredFeature == null,
            "Help shortcuts must follow the same access rules as Settings and the Dashboard.");
        var edits = DiaryGuide.ExtraFor((int)GuideTopic.EditPortion);
        Check(edits is { First: GuideTopic.EditPortion, Last: GuideTopic.Celebrations } &&
            (int)GuideTopic.Privacy == 38 && DiaryGuide.ExtraFor(38)?.First == GuideTopic.Premium &&
            guide.Skip(edits.Start).Take(edits.Count).All(l => l.RequiredFeature == null),
            "Diary edits and goals should be freely accessible without moving existing short tour steps.");
        Check(guide[(int)GuideTopic.EditPortion].Matches("edit barcode servings") &&
            guide[(int)GuideTopic.EditPortion].Matches("custom food correct nutrients") &&
            guide[(int)GuideTopic.EditPortion].Matches("portion grams") &&
            guide[(int)GuideTopic.TargetBars].Matches("red macros nutrients projected") &&
            guide[(int)GuideTopic.Nutrients].Matches("red bar") &&
            guide[(int)GuideTopic.ReviewTargets].Matches("weight 25 kcal undo") &&
            guide[(int)GuideTopic.Celebrations].Matches("sleep activity animations") &&
            guide[(int)GuideTopic.Connect].Matches("watch banner"),
            "Help search should find portion edits, dashboard colours, target reviews and goal celebrations.");
        var practical = DiaryGuide.ExtraFor((int)GuideTopic.QuickPortion);
        Check(guide.Length == 56 && DiaryGuide.ExtraTours.Length == 6 &&
            (int)GuideTopic.Celebrations == 42 && edits?.Resume(42) == 42 &&
            (int)GuideTopic.Recovery == 49 && practical is { Start: 43, Count: 8, Last: GuideTopic.MedicationScan } &&
            practical.Resume(42) == 43 && practical.Resume(47) == 47,
            "The troubleshooting tour must not renumber existing lessons or reuse old saved steps.");
        Check(guide[(int)GuideTopic.QuickPortion].Matches("Enter amount once reset preview") &&
            guide[(int)GuideTopic.QuickReceipt].Matches("quick log edit undo") &&
            guide[(int)GuideTopic.LabelServing].Matches("barcode 1 label serving reset portion") &&
            guide[(int)GuideTopic.NutrientTargets].Matches("sodium after saving projected") &&
            guide[(int)GuideTopic.MissingValues].Matches("partial missing sodium zero") &&
            guide[(int)GuideTopic.SyncReadings].Matches("Health Connect partial permissions failed") &&
            guide[(int)GuideTopic.Recovery].Matches("invalid restore recovery copy"),
            "Find practical lessons by action, error or feature.");
        var package = guide[(int)GuideTopic.MedicationScan];
        Check(package.Matches("medications supplements scan package barcode link") &&
            package.Matches("NPN DIN NDC printed number") &&
            package.Matches("consent FDA NIH Health Canada") &&
            package.Matches("confirm product dose") &&
            guide[(int)GuideTopic.Connect].Matches("profile setup activity level skip watch Health Connect"),
            "Find package scanning and optional watch setup by their steps and printed codes.");
        Check(guide.Skip(43).Take(8).Select(l => l.Destination).SequenceEqual(new[] { GuideTopic.Portion, GuideTopic.Portion,
                GuideTopic.Barcode, GuideTopic.Nutrients, GuideTopic.MissingValues, GuideTopic.Connect, GuideTopic.Restore,
                GuideTopic.MedicationScan }) &&
            guide.Skip(43).Take(5).All(l => l.RequiredFeature ==
                (l.Topic == GuideTopic.LabelServing ? PremiumFeature.Barcode : (PremiumFeature?)null)) &&
            guide[(int)GuideTopic.SyncReadings].RequiredFeature == PremiumFeature.Health &&
            guide[(int)GuideTopic.Recovery].RequiredFeature == PremiumFeature.ImportAndroid &&
            package.RequiredFeature == PremiumFeature.MedicationScanner,
            "Practice actions should open the existing tools with their usual access checks.");
        Check(DiaryGuide.ExtraFor(51) is { First: GuideTopic.AccessTimeline, Count: 5, Last: GuideTopic.DiaryHistory } &&
            guide.Skip(51).Select(l => l.Destination).SequenceEqual(new[] { GuideTopic.Premium, GuideTopic.Barcode,
                GuideTopic.Measurements, GuideTopic.Reminders, GuideTopic.Premium }) &&
            guide.Skip(51).Where(l => l.RequiredFeature != null).Single() is
                { Topic: GuideTopic.ScannerAccess, RequiredFeature: PremiumFeature.Barcode },
            "The access tour preserves old steps and keeps check-ins and notification settings reachable.");
        Check(guide[(int)GuideTopic.AccessTimeline].Matches("day 11 progress 31 51 Windows 100 Android transfers") &&
            guide[(int)GuideTopic.ScannerAccess].Matches("food medication barcode day 30") &&
            guide[(int)GuideTopic.FitnessAccess].Matches("weight 100 activity 50 Recommended tomorrow") &&
            guide[(int)GuideTopic.AccessReminders].Matches("notifications 3 1 daily 10 off") &&
            guide[(int)GuideTopic.DiaryHistory].Matches("day 101 history read-only backup export"),
            "Users can search the access milestones, reminders and history limits.");
        Check(guide.Single(l => l.Topic == GuideTopic.Barcode).Matches("privacy permissions") &&
            BarcodeLookup.AutomaticKey == "automatic_barcode_online" &&
            BarcodeLookup.UseNetwork(false, BarcodeLookup.AutomaticDefault, false) &&
            !BarcodeLookup.UseNetwork(false, true, false, false) &&
            BarcodeLookup.UseNetwork(true, false, false, false) &&
            !BarcodeLookup.UseNetwork(false, false, false) && BarcodeLookup.UseNetwork(false, true, false) &&
            !BarcodeLookup.UseNetwork(false, true, true) && BarcodeLookup.UseNetwork(true, false, true),
            "Default to automatic lookup only on confirmed misses, preserving opt-outs and manual search.");
        Console.WriteLine($"Android guide passed for {guide.Length} lessons, tour upgrades, short tours, search, access and barcode choices.");
    }
}
