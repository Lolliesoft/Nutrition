using System.Globalization;

namespace CalorieContext.Mobile;

internal enum PremiumFeature { Health = 1, Meals, Recipes, Pantry, Shopping, Fasting, ExportAndroid, ImportAndroid, RestoreWindows }
internal enum PremiumMode { Free, Trial, LastDay, Active, Canceled, Expired, Unlocked }
internal enum PremiumPlan { Annual, Monthly }

internal static class PremiumFeatures
{
    internal static string Name(this PremiumFeature feature) => feature switch
    {
        PremiumFeature.Health => "Health",
        PremiumFeature.Meals => "Saved meals & meal plans",
        PremiumFeature.Recipes => "Recipes",
        PremiumFeature.Pantry => "Pantry",
        PremiumFeature.Shopping => "Shopping list",
        PremiumFeature.Fasting => "Intermittent fasting",
        PremiumFeature.ExportAndroid => "Export Android backup",
        PremiumFeature.ImportAndroid => "Import Android backup",
        PremiumFeature.RestoreWindows => "Restore Windows backup",
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };

    // The scanner is free. Only destinations that use paid tools need an access check.
    internal static PremiumFeature? ScanDestination(EntryDestination destination, bool pantry = false, bool ingredient = false) =>
        pantry ? PremiumFeature.Pantry : ingredient ? PremiumFeature.Recipes :
        destination == EntryDestination.Diary ? null : PremiumFeature.Meals;

    internal static PremiumFeature? OpenMeal(EntryDestination destination, bool resume, bool fromSaved) =>
        resume && !fromSaved && destination == EntryDestination.Diary ? null : PremiumFeature.Meals;

    internal static PremiumFeature? SettingsFeature(string? action) => action switch
    {
        "Import Android backup" => PremiumFeature.ImportAndroid,
        "Export Android backup" => PremiumFeature.ExportAndroid,
        "Restore Windows backup" => PremiumFeature.RestoreWindows,
        "Saved meals" or "Meal planner" => PremiumFeature.Meals,
        "Pantry" => PremiumFeature.Pantry,
        _ => null
    };
}

// The access decision is independent of the Android UI, store, diary date and billing provider.
internal readonly record struct PremiumStatus(PremiumMode Mode, PremiumPlan Plan,
    DateTimeOffset? TrialEnds = null, DateTimeOffset? PaidUntil = null, int TrialDay = 0)
{
    internal bool IsPaid => Mode is PremiumMode.Active or PremiumMode.Canceled;
    internal bool IsTrial => Mode is PremiumMode.Trial or PremiumMode.LastDay;

    internal bool Allows(PremiumFeature feature) => Enum.IsDefined(feature) &&
        (Mode == PremiumMode.Unlocked || IsPaid ||
        IsTrial && feature is PremiumFeature.Health or PremiumFeature.Meals
            or PremiumFeature.Recipes or PremiumFeature.Pantry or PremiumFeature.Shopping or PremiumFeature.Fasting
            or PremiumFeature.RestoreWindows);

    internal string Heading => Mode switch
    {
        PremiumMode.Unlocked => "All features included",
        PremiumMode.Trial => $"Trial · Day {TrialDay} of {LocalTrial.Days}",
        PremiumMode.LastDay => $"Trial · Day {LocalTrial.Days} of {LocalTrial.Days}",
        PremiumMode.Active => "Premium active",
        PremiumMode.Canceled => "Renewal canceled",
        PremiumMode.Expired => "Free · Plan ended",
        _ => TrialEnds.HasValue ? "Free · Trial ended" : "Free access"
    };

    // Only a verified period may take priority over the installation's trial. Never
    // project renewals or grant access from a preference, plan selection or old receipt.
    internal static PremiumStatus Resolve(LocalTrial? trial, DateTimeOffset now, VerifiedPeriod? verified)
    {
        if (verified is { } period && Enum.IsDefined(period.Plan) && period.End > period.Start && period.Start <= now)
        {
            var mode = now >= period.End ? PremiumMode.Expired :
                period.Renews ? PremiumMode.Active : PremiumMode.Canceled;
            return new(mode, period.Plan, PaidUntil: period.End);
        }
        if (trial is not { } local) return new(PremiumMode.Free, PremiumPlan.Annual);
        var day = local.Advance(now).Day;
        if (day > LocalTrial.Days)
            return new(PremiumMode.Free, PremiumPlan.Annual, TrialEnds: local.End);
        return new(day == LocalTrial.Days ? PremiumMode.LastDay : PremiumMode.Trial,
            PremiumPlan.Annual, TrialEnds: local.End, TrialDay: day);
    }
}

internal readonly record struct VerifiedPeriod(PremiumPlan Plan, DateTimeOffset Start, DateTimeOffset End, bool Renews);

// One 240-hour period per installation. The highest observed day survives a restart
// or clock correction, including the terminal day. This is separate from diary backups.
internal readonly record struct LocalTrial
{
    internal const int Days = 10;
    internal DateTimeOffset StartUtc { get; }
    internal int Day { get; }
    internal DateTimeOffset End => StartUtc.AddDays(Days);

    private LocalTrial(DateTimeOffset start, int day) => (StartUtc, Day) = (start, day);

    internal static LocalTrial Start(DateTimeOffset now) => new(now.ToUniversalTime(), 1);

    internal LocalTrial Advance(DateTimeOffset now)
    {
        int elapsed = (now - StartUtc).Days;
        int day = Math.Clamp(elapsed + 1, Day, Days + 1);
        return new(StartUtc, day);
    }

    internal string Encode() => FormattableString.Invariant($"{StartUtc.UtcTicks}|{Day}");

    internal static LocalTrial? Decode(string? stored)
    {
        if (stored?.Split('|') is not [var start, var day] ||
            !long.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
            ticks < DateTime.UnixEpoch.Ticks || ticks > DateTime.MaxValue.AddDays(-Days - 1).Ticks ||
            !int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out int highest) ||
            highest is < 1 or > Days + 1) return null;
        return new(new DateTimeOffset(ticks, TimeSpan.Zero), highest);
    }
}
