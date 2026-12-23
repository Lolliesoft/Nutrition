using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// One per navigation window. Only preferences persist, never the readings.
// This runs on the UI context. Native requests are asynchronous.
internal sealed class ConnectedHealth
{
    private const string AutoKey = "health_connect_auto";
    private const string SourceKey = "health_connect_source";
    private readonly Dictionary<(HealthDay, HealthMeasure, string?), (long At, DateTime Checked, HealthRead Row)> recent = new();
    private int revision;
    internal IHealthDataProvider Provider { get; }
    internal HealthSourcePlan Plan { get; private set; }
    internal string? SourceId => Plan.Default;
    internal string Label(HealthMeasure metric) => Plan.Id(metric) is { } id ? Provider.Resolve(id).Name : HealthSources.All;
    internal string Label(IEnumerable<HealthMeasureInfo> types)
    {
        var ids = types.Select(t => Plan.Id(t.Metric)).Distinct().Take(2).ToArray();
        return ids.Length switch
        {
            0 => Source,
            1 => ids[0] is { } id ? Provider.Resolve(id).Name : HealthSources.All,
            _ => "Sources by measurement"
        };
    }
    private static string Key(HealthMeasure metric) => $"{SourceKey}_{(int)metric}";
    internal string Source => SourceId == null ? HealthSources.All : Provider.Resolve(SourceId).Name;

    internal ConnectedHealth(IHealthDataProvider provider, Func<string> initialSelection)
    {
        Provider = provider;
        // Resolve the migration before requesting access. A first grant must not change the default.
        if (!Preferences.Default.ContainsKey(SourceKey)) Preferences.Default.Set(SourceKey, initialSelection());
        string saved = Preferences.Default.Get(SourceKey, "");
        var overrides = new Dictionary<HealthMeasure, string?>();
        foreach (var info in HealthMeasureInfo.All)
        {
            var key = Key(info.Metric);
            if (!Preferences.Default.ContainsKey(key)) continue;
            var id = Preferences.Default.Get(key, "");
            overrides[info.Metric] = id.Length == 0 ? null : id;
        }
        Plan = new(saved.Length == 0 ? null : saved, overrides);
    }

    internal void Select(string? sourceId)
    {
        Preferences.Default.Set(SourceKey, sourceId ?? "");
        Plan = Plan with { Default = sourceId };
        Forget();
    }

    internal void SelectByMeasure(Dictionary<HealthMeasure, string?> choices)
    {
        foreach (var info in HealthMeasureInfo.All)
        {
            var key = Key(info.Metric);
            if (choices.TryGetValue(info.Metric, out var id)) Preferences.Default.Set(key, id ?? "");
            else Preferences.Default.Remove(key);
        }
        Plan = Plan with { Overrides = new Dictionary<HealthMeasure, string?>(choices) };
        Forget();
    }

    internal bool AutoRefresh
    {
        get => PremiumAccess.Allows(PremiumFeature.Health) && Preferences.Default.Get(AutoKey, true);
        set { Preferences.Default.Set(AutoKey, value); Forget(); }
    }

    internal bool DiscoverWorkouts
    {
        get => PremiumAccess.Allows(PremiumFeature.Health) && Preferences.Default.Get("discover_connected_workouts", true);
        set => Preferences.Default.Set("discover_connected_workouts", value);
    }

    // Use the oldest check contributing to this exact date, source and selection, even on a cache hit.
    internal DateTime? CheckedAt(DateOnly date, HealthMeasureInfo[] types)
    {
        var day = HealthDay.For(date, TimeZoneInfo.Local);
        return types.Select(i => recent.TryGetValue((day, i.Metric, Plan.Id(i.Metric)), out var entry)
            ? entry.Checked : (DateTime?)null).Min();
    }

    internal void Forget()
    {
        revision++;
        recent.Clear();
    }

    internal async Task<HealthRead[]> ReadAsync(DateOnly date, HealthMeasureInfo[] types, CancellationToken token,
        bool force = false)
    {
        token.ThrowIfCancellationRequested();
        if (!PremiumAccess.Allows(PremiumFeature.Health) || !Provider.Available || !HealthConnectSummary.InRange(date, DailyNavigation.Today))
            return [];
        var plan = Plan;
        int started = revision;
        var window = HealthDay.For(date, TimeZoneInfo.Local);
        var now = Environment.TickCount64;
        // Reuse an open day's measurements when switching tabs. Never cache a failed request or a denial.
        var missing = types.Where(i => force || !recent.TryGetValue((window, i.Metric, plan.Id(i.Metric)), out var entry)
            || now - entry.At >= 60_000 || !Provider.Allowed(i)).ToArray();
        var fresh = await HealthConnectSummary.ReadAsync(window, plan.Default, Provider.Allowed,
            Provider.ReadAsync, token, missing, plan);
        token.ThrowIfCancellationRequested();
        // Never repopulate the cache after stop, permission changes or a switch away and back.
        if (started != revision || plan != Plan || !Provider.Available || !PremiumAccess.Allows(PremiumFeature.Health)
            || !HealthConnectSummary.InRange(date, DailyNavigation.Today) || window != HealthDay.For(date, TimeZoneInfo.Local))
            return [];
        var results = new List<HealthRead>(types.Length);
        var checkedAt = DateTime.Now;
        foreach (var info in types)
        {
            var key = (window, info.Metric, plan.Id(info.Metric));
            var row = fresh.FirstOrDefault(x => x.Info == info);
            if (!Provider.Allowed(info)) row = new(info, HealthReadState.NoPermission);
            if (row != null)
            {
                if (row.State is HealthReadState.Available or HealthReadState.Empty)
                    recent[key] = (now, checkedAt, row);
                else recent.Remove(key);
            }
            else if (recent.TryGetValue(key, out var cached)) row = cached.Row;
            results.Add(row ?? new(info, HealthReadState.Failed));
        }
        return results.ToArray();
    }
}

// A panel follows the visible page. Leaving a tab or backgrounding the app invalidates even
// an Android callback already on its way back to the UI thread.
internal sealed class ConnectedPanel
{
    private ConnectedHealth? connection;
    private readonly Action clear;
    private readonly Func<CancellationToken, Task> load;
    private CancellationTokenSource? pending;
    private Window? window;
    private bool visible;

    internal ConnectedPanel(Page owner, ConnectedHealth? connection, Action clear, Func<CancellationToken, Task> load)
    {
        this.connection = connection;
        this.clear = clear;
        this.load = load;
        owner.Appearing += (_, _) =>
        {
            window = owner.Window;
            if (window != null)
            {
                window.Resumed += Resume;
                window.Stopped += Stop;
            }
            Resume(null, EventArgs.Empty);
        };
        owner.Disappearing += (_, _) =>
        {
            if (window != null)
            {
                window.Resumed -= Resume;
                window.Stopped -= Stop;
                window = null;
            }
            Stop(null, EventArgs.Empty);
        };
    }

    // The diary attaches its connection after its first overview, so initial reads
    // respect the user's saved measurements and only run while the page is visible.
    internal void Activate(ConnectedHealth source)
    {
        if (connection != null) return;
        connection = source;
        Refresh();
    }

    private void Resume(object? sender, EventArgs e)
    {
        visible = true;
        Refresh();
    }

    private void Stop(object? sender, EventArgs e)
    {
        visible = false;
        Reset();
    }

    private void Reset(bool preserveLayout = false)
    {
        pending?.Cancel();
        pending = null;
        if (!preserveLayout) clear();
    }

    internal async void Refresh(bool preserveLayout = false, bool manual = false)
    {
        if (!visible || connection == null) return;
        if (!PremiumAccess.Allows(PremiumFeature.Health) || (!manual && !connection.AutoRefresh) || !connection.Provider.Available)
        {
            Reset();
            return;
        }
        Reset(preserveLayout);
        using var request = new CancellationTokenSource();
        pending = request;
        try { await load(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or SqliteException or InvalidDataException)
        {
            // Never prevent the rest of the diary from loading when the provider is unavailable.
            if (!request.IsCancellationRequested) clear();
        }
        finally
        {
            if (pending == request) pending = null;
        }
    }
}
