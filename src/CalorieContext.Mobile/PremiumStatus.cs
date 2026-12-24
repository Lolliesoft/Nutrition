using System.Globalization;

namespace CalorieContext.Mobile;

internal enum PremiumFeature { Health = 1, Meals, Recipes, Pantry, Shopping, Fasting, ExportAndroid, ImportAndroid, RestoreWindows,
    Progress, Barcode, MedicationScanner, Activity, Transfer, Diary }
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
        PremiumFeature.Progress => "Progress & reports",
        PremiumFeature.Barcode => "Food barcode scanner",
        PremiumFeature.MedicationScanner => "Medication & supplement scanner",
        PremiumFeature.Activity => "Activity check-ins",
        PremiumFeature.Transfer => "Diary export & encrypted transfer",
        PremiumFeature.Diary => "Add or edit diary entries",
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };

    // Scanning must also respect the destination’s existing access limits.
    internal static PremiumFeature? ScanDestination(EntryDestination destination, bool pantry = false, bool ingredient = false) =>
        pantry ? PremiumFeature.Pantry : ingredient ? PremiumFeature.Recipes :
        destination == EntryDestination.Diary ? PremiumFeature.Barcode : PremiumFeature.Meals;

    internal static PremiumFeature? OpenMeal(EntryDestination destination, bool resume, bool fromSaved) =>
        resume && !fromSaved && destination == EntryDestination.Diary ? PremiumFeature.Barcode : PremiumFeature.Meals;

    internal static PremiumFeature? SettingsFeature(string? action) => action switch
    {
        "Import Android backup" => PremiumFeature.ImportAndroid,
        "Export Android backup" => PremiumFeature.ExportAndroid,
        "Restore Windows backup" => PremiumFeature.RestoreWindows,
        "Encrypted diary transfer" or "Export diary to Windows" => PremiumFeature.Transfer,
        "Activities" => PremiumFeature.Activity,
        "Copy day" => PremiumFeature.Diary,
        "Saved meals" or "Meal planner" => PremiumFeature.Meals,
        "Pantry" => PremiumFeature.Pantry,
        _ => null
    };

    internal static int LockDay(this PremiumFeature feature) => feature switch
    {
        PremiumFeature.Progress or PremiumFeature.Health or PremiumFeature.Meals or PremiumFeature.Recipes
            or PremiumFeature.Pantry or PremiumFeature.Shopping or PremiumFeature.Fasting => LocalTrial.Days + 1,
        PremiumFeature.Barcode or PremiumFeature.MedicationScanner => 31,
        PremiumFeature.Activity => 51,
        PremiumFeature.RestoreWindows or PremiumFeature.Diary => LocalTrial.ReadOnlyDay,
        _ => 1
    };
}

internal sealed record AccessChange(int LockDay, string Title, string Description)
{
    internal static readonly AccessChange[] All =
    [
        new(PremiumFeature.Progress.LockDay(), "Progress & Health",
            "Progress, reports, Health, saved meals, meal planning, recipes, pantry, shopping and fasting move to Premium."),
        new(PremiumFeature.Barcode.LockDay(), "Both barcode scanners",
            "Food and medication package scanning move to Premium. Keep entering items by hand."),
        new(PremiumFeature.Activity.LockDay(), "Activity check-ins",
            "Recording activities moves to Premium. You can still check in your weight."),
        new(PremiumFeature.Diary.LockDay(), "Diary editing",
            "Your diary becomes read-only and Windows restore moves to Premium. Your past entries stay available.")
    ];
}

// Example prices in USD. A store build must use the customer's eligible Google Play offers.
internal static class PremiumPricing
{
    internal const decimal Regular = 8.99m, Offer = 7.99m, Annual = 49.99m;
    internal static int Saving(decimal cost, decimal comparison) =>
        (int)decimal.Round(100 * (1 - cost / comparison), 0, MidpointRounding.AwayFromZero);
    internal static string Usd(decimal price) => "$" + price.ToString("0.00", CultureInfo.InvariantCulture);
}

// The access decision is independent of the Android UI, store, diary date and billing provider.
internal readonly record struct PremiumStatus(PremiumMode Mode, PremiumPlan Plan,
    DateTimeOffset? TrialEnds = null, DateTimeOffset? PaidUntil = null, int TrialDay = 0)
{
    internal bool IsPaid => Mode is PremiumMode.Active or PremiumMode.Canceled;
    internal bool IsTrial => Mode is PremiumMode.Trial or PremiumMode.LastDay;

    internal bool FullAccess => Mode == PremiumMode.Unlocked || IsPaid;
    internal bool Allows(PremiumFeature feature) => Enum.IsDefined(feature) &&
        (FullAccess || (TrialDay > 0 ? TrialDay : IsTrial ? 1 : LocalTrial.ReadOnlyDay) < feature.LockDay());

    internal AccessChange? NextChange
    {
        get
        {
            if (FullAccess || TrialDay <= 0) return null;
            foreach (var item in AccessChange.All)
                if (item.LockDay > TrialDay) return item;
            return null;
        }
    }

    internal int AccessStage => FullAccess ? 0 :
        NextChange is { } item ? Array.IndexOf(AccessChange.All, item) + 1 : AccessChange.All.Length + 1;
    internal int DaysLeft => NextChange is { } item ? item.LockDay - TrialDay : 0;
    internal bool Countdown => DaysLeft is >= 1 and <= 10;
    internal bool MonthlyOffer => !FullAccess && (Countdown || TrialDay is 11 or 31 or 51 or LocalTrial.ReadOnlyDay);
    internal DateTimeOffset? ChangeTime(AccessChange item) => TrialEnds?.AddDays(item.LockDay - 1 - LocalTrial.Days);

    internal string Heading => Mode switch
    {
        PremiumMode.Unlocked => "All features included",
        PremiumMode.Trial => $"Trial · Day {TrialDay} of {LocalTrial.Days}",
        PremiumMode.LastDay => $"Trial · Day {LocalTrial.Days} of {LocalTrial.Days}",
        PremiumMode.Active => "Premium active",
        PremiumMode.Canceled => "Renewal canceled",
        _ when !Allows(PremiumFeature.Diary) => "Read-only diary",
        _ => $"Day {TrialDay} · Limited access"
    };

    // Only a verified period may take priority over the installation's trial. Never
    // project renewals or grant access from a preference, plan selection or old receipt.
    internal static PremiumStatus Resolve(LocalTrial? trial, DateTimeOffset now, VerifiedPeriod? verified)
    {
        var elapsed = trial?.Advance(now);
        if (verified is { } period && Enum.IsDefined(period.Plan) && period.End > period.Start && period.Start <= now)
        {
            var mode = now >= period.End ? PremiumMode.Expired :
                period.Renews ? PremiumMode.Active : PremiumMode.Canceled;
            return new(mode, period.Plan, elapsed?.End, period.End, elapsed?.Day ?? 0);
        }
        if (elapsed is not { } local) return new(PremiumMode.Free, PremiumPlan.Annual);
        var day = local.Day;
        if (day > LocalTrial.Days)
            return new(PremiumMode.Free, PremiumPlan.Annual, TrialEnds: local.End, TrialDay: day);
        return new(day == LocalTrial.Days ? PremiumMode.LastDay : PremiumMode.Trial,
            PremiumPlan.Annual, TrialEnds: local.End, TrialDay: day);
    }
}

internal readonly record struct VerifiedPeriod(PremiumPlan Plan, DateTimeOffset Start, DateTimeOffset End, bool Renews);

// Preserve the original installation timestamp across upgrades and paid periods.
// The highest observed day survives a restart
// or clock correction, including the terminal day. This is separate from diary backups.
internal readonly record struct LocalTrial
{
    internal const int Days = 10;
    internal const int ReadOnlyDay = 101;
    internal DateTimeOffset StartUtc { get; }
    internal int Day { get; }
    internal DateTimeOffset End => StartUtc.AddDays(Days);

    private LocalTrial(DateTimeOffset start, int day) => (StartUtc, Day) = (start, day);

    internal static LocalTrial Start(DateTimeOffset now) => new(now.ToUniversalTime(), 1);

    internal LocalTrial Advance(DateTimeOffset now)
    {
        int elapsed = (now - StartUtc).Days;
        int day = Math.Clamp(elapsed + 1, Day, ReadOnlyDay);
        return new(StartUtc, day);
    }

    internal string Encode() => FormattableString.Invariant($"{StartUtc.UtcTicks}|{Day}");

    internal static LocalTrial? Decode(string? stored)
    {
        if (stored?.Split('|') is not [var start, var day] ||
            !long.TryParse(start, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) ||
            ticks < DateTime.UnixEpoch.Ticks || ticks > DateTime.MaxValue.AddDays(-ReadOnlyDay).Ticks ||
            !int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out int highest) ||
            highest is < 1 or > ReadOnlyDay) return null;
        return new(new DateTimeOffset(ticks, TimeSpan.Zero), highest);
    }
}
