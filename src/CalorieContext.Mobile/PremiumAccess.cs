namespace CalorieContext.Mobile;

internal static class PremiumAccess
{
#if PRIVATE_DEVELOPMENT_APK
    internal static bool Staged => false;
#else
    internal static bool Staged => true;
#endif
    private const string TrialKey = "premium.local-trial.v1";
    private const string RetiredKey = "development.premium.simulation.v1";
    private static readonly object Sync = new();
    private static LocalTrial? trial;
    private static bool opening;

    internal static void StartSession()
    {
        lock (Sync)
        {
            // Test receipts from pre-357 builds never represent purchases or consume trial time.
            Preferences.Default.Remove(RetiredKey);
#if !PRIVATE_DEVELOPMENT_APK
            if (trial is null && !Preferences.Default.ContainsKey(TrialKey))
                Save(LocalTrial.Start(DateTimeOffset.UtcNow));
#endif
        }
    }

    private static void Save(LocalTrial value)
    {
        Preferences.Default.Set(TrialKey, value.Encode());
        trial = value;
    }

    internal static PremiumStatus Current
    {
        get
        {
#if PRIVATE_DEVELOPMENT_APK
            return new(PremiumMode.Unlocked, PremiumPlan.Annual);
#else
            lock (Sync)
            {
                // Background reads before first launch cannot grant access or start a trial.
                trial ??= LocalTrial.Decode(Preferences.Default.Get(TrialKey, ""));
                var now = DateTimeOffset.UtcNow;
                if (trial is { } saved)
                {
                    var updated = saved.Advance(now);
                    if (updated != saved) Save(updated);
                }
                return PremiumStatus.Resolve(trial, now, verified: null);
            }
#endif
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
        // Never replay a blocked action after returning from the offer.
        return false;
    }
}
