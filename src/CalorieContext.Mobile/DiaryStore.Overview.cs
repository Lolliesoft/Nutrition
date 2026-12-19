using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace CalorieContext.Mobile;

internal sealed record ChartPin(string Measure, int Days)
{
    internal int Index => Array.FindIndex(HistoryComparison.Metrics, metric => metric.Name == Measure);
    internal bool Valid => Index >= 0 && HistoryComparison.Lengths.Contains(Days);
    internal string Label => $"{Measure} · {Days} days";
}

internal sealed record OverviewSettings
{
    internal static readonly string[] ProgressCards = ["Calories", "Connected activity", "Weight", "Weekly comparison", "Macros", "Water"];
    internal static readonly string[] HealthCards = ["Health Advisor", "Biometrics", "Appointments", "Medications & supplements", "Activity"];
    internal const int PinLimit = 6;
    public ChartPin[] Pins { get; init; } = [];
    public string[] Progress { get; init; } = [..ProgressCards];
    public string[] Health { get; init; } = [..HealthCards];
    public string[] Hidden { get; init; } = [];
    // Only the layout preferences travel with a backup. Connected readings stay on the device.
    // Use a regular setter so source-generated JSON keeps the initializer when a v0.7.156 layout omits this key.
    public HealthMeasure[] Connected { get; set; } = [];
    public bool ConnectedTrends { get; init; }
    public bool ConnectedChanges { get; init; }
    public ReviewWeek Week { get; set; }

    internal bool Valid => Pins is { Length: <= PinLimit } && Pins.All(p => p is { Valid: true }) && Pins.Distinct().Count() == Pins.Length
        && Progress != null && Progress.Order().SequenceEqual(ProgressCards.Order())
        && Health != null && Health.Order().SequenceEqual(HealthCards.Order())
        && Hidden != null && Hidden.Distinct().Count() == Hidden.Length && Hidden.All(HealthCards.Contains)
        && ConnectedOverview.ValidSelection(Connected) && Enum.IsDefined(Week);
    internal OverviewSettings TogglePin(ChartPin pin) => this with
    {
        Pins = Pins.Contains(pin) ? Pins.Where(p => p != pin).ToArray() : [..Pins, pin]
    };
}

internal sealed partial class DiaryStore
{
    internal OverviewSettings ReadOverviewSettings()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        return ReadOverviewSettings(cmd);
    }

    private static OverviewSettings ReadOverviewSettings(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT value FROM settings WHERE key='overview_sections';";
        if (cmd.ExecuteScalar() is not string data) return new();
        try
        {
            if (JsonSerializer.Deserialize(data, DiaryJsonContext.Default.OverviewSettings) is { Valid: true } settings) return settings;
        }
        catch (JsonException ex) { throw new InvalidDataException("Unreadable chart preferences.", ex); }
        throw new InvalidDataException("Invalid chart preferences.");
    }

    internal OverviewSettings ChangeOverview(Func<OverviewSettings, OverviewSettings> change)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var saved = change(ReadOverviewSettings(cmd));
        if (!saved.Valid) throw new InvalidDataException("Check your chart choices. Pin up to six comparisons.");
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES('overview_sections',$json) ON CONFLICT(key) DO UPDATE SET value=excluded.value;";
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(saved, DiaryJsonContext.Default.OverviewSettings));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return saved;
    }

    // All pinned charts share one date-indexed read, regardless of the number of cards.
    internal (OverviewSettings Layout, HistoryComparison[] Reports) ReadPinnedCharts(DateOnly end)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var layout = ReadOverviewSettings(cmd);
        if (layout.Pins.Length == 0) return (layout, []);
        var first = BiometricHistory.Start(end, layout.Pins.Max(p => p.Days) * 2);
        var foods = ReadDiaryRange(db, tx, first, end);
        return (layout, layout.Pins.Select(p => HistoryComparison.ForNutrition(end, p.Days,
            HistoryComparison.Metrics[p.Index], foods, null)).ToArray());
    }
}
