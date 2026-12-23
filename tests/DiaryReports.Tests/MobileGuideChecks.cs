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
        Check(guide.Length == DiaryGuide.PerDay * 2 && guide.Select(l => l.Topic).SequenceEqual(Enum.GetValues<GuideTopic>()) &&
            guide.All(x => x.Where.Length > 5 && x.Action.Length > 4 && x.Try.Length > 30 && x.Tip.Length > 30),
            "All topics need instructions and action.");
        Check(guide.Any(l => l.Topic == GuideTopic.Connect && l.Matches("FITBIT  sync")) &&
            guide.Any(l => l.Topic == GuideTopic.Backup && l.Matches("windows ZIP")) &&
            !guide.Any(l => l.Matches("zzzzx")), "Match all words across offline instructions.");
        Check(guide.Single(l => l.Topic == GuideTopic.Barcode).Matches("privacy permissions") &&
            BarcodeLookup.AutomaticKey == "automatic_barcode_online" &&
            BarcodeLookup.UseNetwork(false, BarcodeLookup.AutomaticDefault, false) &&
            !BarcodeLookup.UseNetwork(false, true, false, false) &&
            BarcodeLookup.UseNetwork(true, false, false, false) &&
            !BarcodeLookup.UseNetwork(false, false, false) && BarcodeLookup.UseNetwork(false, true, false) &&
            !BarcodeLookup.UseNetwork(false, true, true) && BarcodeLookup.UseNetwork(true, false, true),
            "Default to automatic lookup only on confirmed misses, preserving opt-outs and manual search.");
        Console.WriteLine("Android guide, first two active days, help search and barcode choices passed.");
    }
}
