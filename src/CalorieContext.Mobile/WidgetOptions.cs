using System.Text.Json;

namespace CalorieContext.Mobile;

internal enum HomeWidgetKind { Daily, Quick, Compact }
internal enum WidgetAction { Food, Water, Scan, Check }

// The launcher can keep an old PendingIntent across a date change or an app upgrade.
// Bind edits to exactly what was offered, even when two units have the same default volume.
internal readonly record struct WidgetTap(int Revision, int DayNumber, int Unit, int AmountMl)
{
    internal bool Current(int revision, DateOnly day) =>
        Revision > 0 && Revision == revision && DayNumber == day.DayNumber;

    internal bool CanEdit(int revision, DateOnly day, WaterDay water,
        WidgetInstance item, WidgetOptions options, PremiumStatus access) =>
        access.Allows(PremiumFeature.Diary) && Current(revision, day) && water.Day == day &&
        options.HasWater(item) && Unit == (int)water.Unit && AmountMl == options.Amount(water.Unit);

    internal static bool CanUndo(DashboardWaterChange? change, WaterDay water, PremiumStatus access) =>
        access.Allows(PremiumFeature.Diary) && change != null && change.Day == water.Day && change.After.Matches(water);
}

internal sealed record WidgetInstance(int Id, HomeWidgetKind Kind, int Width, int Height)
{
    internal bool Compact => Kind == HomeWidgetKind.Compact || Kind == HomeWidgetKind.Daily && Width is > 0 and < 238;
    internal bool IconsOnly(int count, float scale) =>
        Width > 0 && Width < count * 51 * Math.Max(1f, scale);

    internal bool FitsRefresh(bool withUndo, float scale) =>
        !Compact || Width == 0 || Width >= 70 + (withUndo ? 30 : 0) + 54 * Math.Max(1f, scale);

    internal bool Short => Height is > 0 and < 140;
    // The title, padding and controls consume 76 dp on Daily, up to 79 dp on Compact.
    // Keep the ring beside the text if its inner diameter cannot fit both lines.
    internal bool SideRing(string number, string caption, float fontScale, bool waterVisible)
    {
        int available = Height - (Compact ? (waterVisible ? 79 : 41) : 76);
        int required = caption.Length > 9 || number.Length > 5 ? 72 : 62;
        return Height <= 0 || available < required * Math.Max(1f, fontScale);
    }
    internal string Title => Kind switch { HomeWidgetKind.Daily => "Daily overview", HomeWidgetKind.Quick => "Quick add", _ => "Compact" };
    internal string Key => $"home_widget_{Kind}_{Id}";
}

// Device-local preferences. No launcher IDs or visibility choices travel with a diary backup.
internal sealed record WidgetOptions
{
    public bool Totals { get; init; }
    public bool Consumed { get; init; }
    public bool Protein { get; init; } = true;
    public bool Carbs { get; init; } = true;
    public bool Fat { get; init; } = true;
    public bool Water { get; init; } = true;
    public int? DrinkMl { get; init; }
    public WidgetAction[] Actions { get; init; } = Enum.GetValues<WidgetAction>();

    internal bool Valid => (DrinkMl == null || WaterEntry.IsValidAmount(DrinkMl.Value))
        && Actions is { Length: >= 1 and <= 4 } && Actions.All(Enum.IsDefined) && Actions.Distinct().Count() == Actions.Length;
    internal bool HasWater(WidgetInstance instance) => instance.Kind == HomeWidgetKind.Quick ? Actions.Contains(WidgetAction.Water) : Water;

    internal static (bool Totals, bool Water) Requirements(IEnumerable<(WidgetInstance Item, WidgetOptions Options)> widgets)
    {
        bool water = false;
        foreach (var (item, options) in widgets)
        {
            if (item.Kind != HomeWidgetKind.Quick && options.Totals) return (true, true);
            water |= options.HasWater(item);
        }
        return (false, water);
    }
    internal int Amount(WaterUnit unit) => DrinkMl ?? unit.QuickAmount();
    internal string Encode() => Valid ? JsonSerializer.Serialize(this, DiaryJsonContext.Default.WidgetOptions)
        : throw new InvalidDataException("Invalid widget settings.");
    internal static WidgetOptions Decode(string? json)
    {
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                if (JsonSerializer.Deserialize(json, DiaryJsonContext.Default.WidgetOptions) is { Valid: true } prefs) return prefs;
            }
            catch (JsonException) { }
        }
        return new();
    }

    internal static string Label(WidgetAction item) => item switch
    {
        WidgetAction.Food => "Log food", WidgetAction.Water => "Water", WidgetAction.Scan => "Scan", _ => "Check in"
    };
}
