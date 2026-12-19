namespace CalorieContext.Mobile;

// Values are stored in Android backups. Keep their numeric identifiers stable.
internal enum DashboardShortcut { Water = 0, Notes = 1, CheckIn = 2, Barcode = 3, Fasting = 4, CopyDay = 5 }

internal enum DashboardSection { Nutrition, Connected, Advisor, Fasting }
internal enum DashboardLink { Recipes, MealPlan, Workouts, Shopping, Goals, Recap, Kitchen }
internal enum DashboardLinkStyle { Standard, Icons, MoreOnly }

internal enum DashboardWatchStyle { Standard, Compact, Detailed }

internal sealed record DashboardSettings
{
    public DashboardSection[] Sections { get; set; } = Enum.GetValues<DashboardSection>();
    public DashboardLink[] Links { get; set; } = [DashboardLink.Recipes, DashboardLink.MealPlan, DashboardLink.Workouts];
    public DashboardLinkStyle LinkStyle { get; set; }
    public DashboardShortcut[] Order { get; init; } = Enum.GetValues<DashboardShortcut>();
    public DashboardShortcut[] Hidden { get; init; } = [];
    // Earlier backups omit this property. The serializer's default (false) selects the new layout.
    public bool WaterInShortcutRow { get; init; }
    public bool RememberMeals { get; init; } = true;
    public bool RememberNutrition { get; init; } = true;
    public bool ShowNutrients { get; init; }
    public bool AdvisorAlerts { get; init; }
    public bool CompactSummary { get; init; }
    public bool HideActivity { get; init; }
    public DashboardWatchStyle WatchStyle { get; set; }
    public HealthMeasure[] Watch { get; set; } = HealthMeasureInfo.Dashboard.Select(i => i.Metric).ToArray();
    internal static readonly HealthMeasureInfo[] WatchOptions = [.. HealthMeasureInfo.ChartTypes, HealthMeasureInfo.Weight];
    public bool HideGreeting { get; init; }
    public bool DailyNutritionButton { get; init; }
    public bool WeeklyBudgetButton { get; init; }
    public DailyFocus Focus { get; init; }
    // Null means no explicit choice yet. An empty list means all meals collapsed.
    public string[]? ExpandedMeals { get; init; }
    public bool MedicationsExpanded { get; init; }

    internal bool IsValid => Enum.IsDefined(Focus) && Order is not null && Hidden is not null
        && Sections != null && Sections.Order().SequenceEqual(Enum.GetValues<DashboardSection>())
        && Enum.IsDefined(LinkStyle) && Links is { Length: 3 } && Links.All(Enum.IsDefined) && Links.Distinct().Count() == 3
        && Enum.IsDefined(WatchStyle) && Watch is { Length: >= 1 and <= 4 } && Watch.Distinct().Count() == Watch.Length
        && Watch.All(metric => WatchOptions.Any(i => i.Metric == metric))
        && Order.Order().SequenceEqual(Enum.GetValues<DashboardShortcut>())
        && Hidden.All(Order.Contains) && Hidden.Distinct().Count() == Hidden.Length
        && (ExpandedMeals is null || ExpandedMeals.All(name => !string.IsNullOrWhiteSpace(name)));

    internal static string Label(DashboardSection section) => section switch
    {
        DashboardSection.Nutrition => "Nutrition summary",
        DashboardSection.Connected => "Connected activity",
        DashboardSection.Advisor => "Health Advisor alerts",
        DashboardSection.Fasting => "Fasting timer",
        _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    internal static string Label(DashboardLink link) => link switch
    {
        DashboardLink.MealPlan => "Meal plan",
        DashboardLink.Shopping => "Shopping list",
        DashboardLink.Goals => "Goal calendar",
        DashboardLink.Recap => "Weekly recap",
        _ => link.ToString()
    };

    internal DashboardLink[] MoreLinks => Enum.GetValues<DashboardLink>()
        .Where(link => LinkStyle == DashboardLinkStyle.MoreOnly || !Links.Contains(link)).ToArray();

    internal static string Label(DashboardShortcut shortcut) => shortcut switch
    {
        DashboardShortcut.Water => "Log water",
        DashboardShortcut.Notes => "Diary notes",
        DashboardShortcut.CheckIn => "Check-in",
        DashboardShortcut.Barcode => "Scan barcode",
        DashboardShortcut.Fasting => "Intermittent fasting",
        DashboardShortcut.CopyDay => "Copy day",
        _ => throw new ArgumentOutOfRangeException(nameof(shortcut))
    };

    internal bool ShowWaterByCalories => !WaterInShortcutRow && !Hidden.Contains(DashboardShortcut.Water);

    internal DashboardShortcut[] Visible(double width)
    {
        // Leave space for More and for the water total with a four-digit goal.
        double available = width - 44;
        var result = new List<DashboardShortcut>();
        foreach (var item in Order.Except(Hidden))
        {
            if (item == DashboardShortcut.Water && !WaterInShortcutRow) continue;
            double required = (item == DashboardShortcut.Water ? 144 : 44) + 3;
            if (available < required) break;
            result.Add(item);
            available -= required;
        }
        return result.ToArray();
    }
}
