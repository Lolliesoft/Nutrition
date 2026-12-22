namespace CalorieContext.Mobile;

// Development builds only. This provider has no Play client, purchase tokens, account or network.
// Replace it with a verified entitlement provider and remove the simulator before Play distribution.
internal static class PremiumAccess
{
    private const string Key = "development.premium.simulation.v1";
    private static readonly object Sync = new();
    private static PremiumSimulation? cached;
    private static bool opening;

    private static PremiumSimulation Read() =>
        cached ??= PremiumSimulation.Decode(Preferences.Default.Get(Key, ""));

    private static void Save(PremiumSimulation value)
    {
        if (value == default) Preferences.Default.Remove(Key);
        else Preferences.Default.Set(Key, value.Encode());
        cached = value;
    }

    internal static PremiumStatus Current
    {
        get
        {
            lock (Sync)
            {
                var scenario = Read();
                var status = scenario.At(DateTimeOffset.UtcNow);
                // Once observed, an expiry survives a clock correction and an app restart.
                if (status.Mode != scenario.Mode && status.Mode is PremiumMode.Free or PremiumMode.Expired)
                    Save(scenario with { Mode = status.Mode, Receipt = status.Mode == PremiumMode.Expired
                        ? PremiumMode.Expired : scenario.Receipt });
                return status;
            }
        }
    }

    internal static bool Allows(PremiumFeature feature) => Current.Allows(feature);

    internal static async Task<bool> RequireAsync(Page from, PremiumFeature feature)
    {
        if (Allows(feature)) return true;
        if (opening || from is PremiumPage || from.Navigation.NavigationStack.LastOrDefault() is PremiumPage)
            return false;
        opening = true;
        try { await from.Navigation.PushAsync(new PremiumPage(feature)); }
        finally { opening = false; }
        // Never replay a blocked scan, restore, or other action after returning from the offer.
        return false;
    }

    internal static void Select(PremiumMode mode, PremiumPlan plan) =>
        Change(state => state.Select(mode, plan, DateTimeOffset.UtcNow));
    internal static void Purchase(PremiumPlan plan) => Select(PremiumMode.Active, plan);
    internal static void Cancel() => Change(state => state.Cancel(DateTimeOffset.UtcNow));
    internal static bool Restore() => Change(state => state.Restore(DateTimeOffset.UtcNow));
    internal static void Reset() => Change(_ => default(PremiumSimulation));

    private static bool Change(Func<PremiumSimulation, PremiumSimulation?> transition)
    {
        lock (Sync)
        {
            if (transition(Read()) is not { } next) return false;
            Save(next);
        }
        _ = ReminderPreferences.RefreshAllAsync();
        _ = HomeWidgets.RefreshAsync();
        return true;
    }
}
