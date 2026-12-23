using System.Globalization;

namespace CalorieContext.Mobile;

internal enum PremiumFeature { Barcode, Health, Meals, Recipes, Pantry, Shopping, Fasting, ExportAndroid, ImportAndroid, RestoreWindows }
internal enum PremiumMode { Unlocked, Trial, LastDay, Free, Active, Canceled, Expired }
internal enum PremiumPlan { Annual, Monthly }

internal static class PremiumFeatures
{
    internal static string Name(this PremiumFeature feature) => feature switch
    {
        PremiumFeature.Barcode => "Barcode scanner",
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

    internal bool Allows(PremiumFeature feature) => Mode == PremiumMode.Unlocked || IsPaid ||
        IsTrial && feature is PremiumFeature.Barcode or PremiumFeature.Health or PremiumFeature.Meals
            or PremiumFeature.Recipes or PremiumFeature.Pantry or PremiumFeature.Shopping or PremiumFeature.Fasting
            or PremiumFeature.RestoreWindows;
}

// Local development fixture only. These dates and receipts must never grant a Play entitlement.
// Keep a sample purchase separate from the displayed scenario so Restore can be tested after
// switching to a simulated fresh installation. No receipt ever goes into a diary or transfer.
internal readonly record struct PremiumSimulation(PremiumMode Mode, PremiumPlan Plan,
    DateTimeOffset Anchor, PremiumMode Receipt = PremiumMode.Unlocked, PremiumPlan ReceiptPlan = PremiumPlan.Annual,
    DateTimeOffset ReceiptAnchor = default)
{
    internal PremiumStatus At(DateTimeOffset now)
    {
        switch (Mode)
        {
            case PremiumMode.Trial:
            case PremiumMode.LastDay:
            case PremiumMode.Free:
                // Anchor is the first instant outside the trial. Count ten complete 24-hour days.
                if (Mode == PremiumMode.Free || now >= Anchor)
                    return new(PremiumMode.Free, Plan, TrialEnds: Anchor);
                int day = Math.Clamp(1 + (int)Math.Floor((now - Anchor.AddDays(-10)).TotalDays), 1, 10);
                return new(day == 10 ? PremiumMode.LastDay : PremiumMode.Trial, Plan, TrialEnds: Anchor, TrialDay: day);
            case PremiumMode.Active:
                // Advance from the original purchase date, avoiding month-end drift on renewals.
                int period = Plan == PremiumPlan.Monthly ? 1 : 12;
                int months = Math.Max(0, (now.Year - Anchor.Year) * 12 + now.Month - Anchor.Month);
                int elapsed = months / period * period;
                var renewal = Anchor.AddMonths(elapsed);
                if (elapsed == 0 || renewal <= now) renewal = Anchor.AddMonths(elapsed + period);
                return new(Mode, Plan, PaidUntil: renewal);
            case PremiumMode.Canceled:
            case PremiumMode.Expired:
                return new(Mode == PremiumMode.Canceled && now < Anchor ? PremiumMode.Canceled : PremiumMode.Expired,
                    Plan, PaidUntil: Anchor);
            default:
                return new(PremiumMode.Unlocked, Plan);
        }
    }

    internal PremiumSimulation Select(PremiumMode mode, PremiumPlan plan, DateTimeOffset now)
    {
        now = now.ToUniversalTime();
        var anchor = mode switch
        {
            PremiumMode.Trial => now.AddDays(10),
            PremiumMode.LastDay => now.AddDays(1),
            PremiumMode.Canceled => now.AddMonths(plan == PremiumPlan.Annual ? 12 : 1),
            _ => now
        };
        return mode is PremiumMode.Active or PremiumMode.Canceled or PremiumMode.Expired
            ? new(mode, plan, anchor, mode, plan, anchor)
            : this with { Mode = mode, Plan = plan, Anchor = anchor };
    }

    internal PremiumSimulation Cancel(DateTimeOffset now) =>
        Mode == PremiumMode.Active && At(now).PaidUntil is { } end
            ? new(PremiumMode.Canceled, Plan, end, PremiumMode.Canceled, Plan, end)
            : this;

    internal PremiumSimulation? Restore(DateTimeOffset now)
    {
        var result = this with { Mode = Receipt, Plan = ReceiptPlan, Anchor = ReceiptAnchor };
        return result.At(now).IsPaid ? result : null;
    }

    internal string Encode() => FormattableString.Invariant(
        $"1|{Mode}|{Plan}|{Anchor.UtcTicks}|{Receipt}|{ReceiptPlan}|{ReceiptAnchor.UtcTicks}");

    internal static PremiumSimulation Decode(string? value)
    {
        if (value?.Split('|') is not ["1", var mode, var plan, var date, var receipt, var receiptPlan, var receiptDate]
            || !Parse(mode, out PremiumMode scenario) || !Parse(plan, out PremiumPlan period)
            || !Parse(receipt, out PremiumMode payment) || !Parse(receiptPlan, out PremiumPlan paidPeriod)
            || payment is not (PremiumMode.Unlocked or PremiumMode.Active or PremiumMode.Canceled or PremiumMode.Expired)
            || !ReadDate(date, scenario, out var anchor) || !ReadDate(receiptDate, payment, out var paidAnchor))
            return default;
        return new(scenario, period, anchor, payment, paidPeriod, paidAnchor);

        static bool Parse<T>(string raw, out T parsed) where T : struct, Enum =>
            Enum.TryParse(raw, out parsed) && parsed.ToString() == raw && Enum.IsDefined(parsed);
        static bool ReadDate(string raw, PremiumMode mode, out DateTimeOffset result)
        {
            result = default;
            if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)) return false;
            if (ticks == 0) return mode == PremiumMode.Unlocked;
            if (ticks < DateTime.UnixEpoch.Ticks || ticks >= DateTime.MaxValue.AddYears(-2).Ticks) return false;
            result = new(ticks, TimeSpan.Zero);
            return true;
        }
    }
}
