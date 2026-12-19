using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

// One per navigation window. Only preferences persist, never the readings.
// This runs on the UI context. Native requests are asynchronous.
internal sealed class ConnectedHealth
{
    private const string AutoKey = "health_connect_auto";
    private const string SourceKey = "health_connect_source";
    private readonly Dictionary<(HealthDay, HealthMeasure, string?), (long At, HealthRead Row)> recent = new();
    internal IHealthDataProvider Provider { get; }
    internal string? SourceId { get; private set; }
    internal string Source => SourceId == null ? HealthSources.All : Provider.Resolve(SourceId).Name;

    internal ConnectedHealth(IHealthDataProvider provider, Func<string> initialSelection)
    {
        Provider = provider;
        // Resolve the migration before requesting access. A first grant must not change the default.
        if (!Preferences.Default.ContainsKey(SourceKey)) Preferences.Default.Set(SourceKey, initialSelection());
        string saved = Preferences.Default.Get(SourceKey, "");
        SourceId = saved.Length == 0 ? null : saved;
    }

    internal void Select(string? sourceId)
    {
        Preferences.Default.Set(SourceKey, sourceId ?? "");
        SourceId = sourceId;
        Forget();
    }

    internal bool AutoRefresh
    {
        get => Preferences.Default.Get(AutoKey, true);
        set { Preferences.Default.Set(AutoKey, value); Forget(); }
    }

    internal bool DiscoverWorkouts
    {
        get => Preferences.Default.Get("discover_connected_workouts", true);
        set => Preferences.Default.Set("discover_connected_workouts", value);
    }

    internal DateTime? LastRefresh { get; private set; }

    internal void Forget()
    {
        recent.Clear();
        LastRefresh = null;
    }

    internal async Task<HealthRead[]> ReadAsync(DateOnly date, HealthMeasureInfo[] types, CancellationToken token,
        bool force = false)
    {
        token.ThrowIfCancellationRequested();
        if (!Provider.Available || !HealthConnectSummary.InRange(date, DailyNavigation.Today))
            return [];
        var source = SourceId;
        var window = HealthDay.For(date, TimeZoneInfo.Local);
        var now = Environment.TickCount64;
        // Reuse an open day's measurements when switching tabs. Never cache a failed request or a denial.
        var missing = types.Where(i => force || !recent.TryGetValue((window, i.Metric, source), out var entry)
            || now - entry.At >= 60_000 || !Provider.Allowed(i)).ToArray();
        var fresh = await HealthConnectSummary.ReadAsync(window, source, Provider.Allowed,
            Provider.ReadAsync, token, missing);
        token.ThrowIfCancellationRequested();
        var results = new List<HealthRead>(types.Length);
        foreach (var info in types)
        {
            var key = (window, info.Metric, source);
            var row = fresh.FirstOrDefault(x => x.Info == info);
            if (!Provider.Allowed(info)) row = new(info, HealthReadState.NoPermission);
            if (row != null)
            {
                if (row.State is HealthReadState.Available or HealthReadState.Empty)
                    recent[key] = (now, row);
                else recent.Remove(key);
            }
            else if (recent.TryGetValue(key, out var cached)) row = cached.Row;
            results.Add(row ?? new(info, HealthReadState.Failed));
        }
        if (source != SourceId) return [];
        if (fresh.Any(row => row.State is HealthReadState.Available or HealthReadState.Empty))
            LastRefresh = DateTime.Now;
        return results.ToArray();
    }
}

// A panel follows the visible page. Leaving a tab or backgrounding the app invalidates even
// an Android callback already on its way back to the UI thread.
internal sealed class ConnectedPanel
{
    private readonly ConnectedHealth connection;
    private readonly Action clear;
    private readonly Func<CancellationToken, Task> load;
    private CancellationTokenSource? pending;
    private Window? window;
    private bool visible;

    internal ConnectedPanel(Page owner, ConnectedHealth connection, Action clear, Func<CancellationToken, Task> load)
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
        if (!visible) return;
        if ((!manual && !connection.AutoRefresh) || !connection.Provider.Available)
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
