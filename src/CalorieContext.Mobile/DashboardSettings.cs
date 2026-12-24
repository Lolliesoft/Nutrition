namespace CalorieContext.Mobile;

// Values are stored in Android backups. Keep their numeric identifiers stable.
internal enum DashboardShortcut { Water = 0, Notes = 1, CheckIn = 2, Barcode = 3, Fasting = 4, CopyDay = 5 }

internal enum DashboardSection { Nutrition, Connected, Advisor, Fasting }
internal enum DashboardLink { Recipes, MealPlan, Workouts, Shopping, Goals, Recap, Kitchen, Pantry, NewRecipe }
internal enum DashboardPreset { Nutrition, Minimal, Fitness, Health, Kitchen }
internal enum DashboardLinkStyle { Standard, Icons, MoreOnly }
internal enum DashboardLinkPresentation { Both, Text, Icons }

internal enum DashboardWatchStyle { Standard, Compact, Detailed }

internal sealed record DashboardSettings
{
    public DashboardSection[] Sections { get; set; } = Enum.GetValues<DashboardSection>();
    public DashboardLink[] Links { get; set; } = [DashboardLink.Recipes, DashboardLink.MealPlan, DashboardLink.Workouts];
    public DashboardLinkStyle LinkStyle { get; set; }
    public DashboardShortcut[] Order { get; init; } = [DashboardShortcut.Barcode, DashboardShortcut.Water,
        DashboardShortcut.Notes, DashboardShortcut.CheckIn, DashboardShortcut.Fasting, DashboardShortcut.CopyDay];
    public bool ShortcutsCustomized { get; init; }
    public DashboardShortcut[] Hidden { get; init; } = [];
    // Earlier backups omit this property. The serializer's default (false) selects the new layout.
    public bool WaterInShortcutRow { get; init; }
    public bool RememberMeals { get; init; } = true;
    public bool RememberNutrition { get; init; } = true;
    public bool ShowNutrients { get; init; }
    public bool AdvisorAlerts { get; init; }
    public bool ShowHealthSummary { get; init; } = true;
    public bool CompactSummary { get; init; }
    public bool HideActivity { get; init; }
    public DashboardWatchStyle WatchStyle { get; set; }
    public HealthMeasure[] Watch { get; set; } = HealthMeasureInfo.Dashboard.Select(i => i.Metric).ToArray();
    internal static readonly HealthMeasureInfo[] WatchOptions = [.. HealthMeasureInfo.ChartTypes, HealthMeasureInfo.Weight];
    public bool HideGreeting { get; init; }
    public bool DailyNutritionButton { get; init; }
    public bool WeeklyBudgetButton { get; init; }
    public bool NextMealCard { get; init; }
    public bool KitchenCard { get; init; }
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
        DashboardSection.Connected => "Activity & net calories",
        DashboardSection.Advisor => "Health Advisor alerts",
        DashboardSection.Fasting => "Fasting timer",
        _ => throw new ArgumentOutOfRangeException(nameof(section))
    };

    internal static (bool ShowEditCaption, double BrandSize) HeaderPresentation(double width, double scale)
    {
        // Reserve the logo, spacing and three touch targets before accounting for Android text scaling.
        const int reserved = 52 + 3 * 44;
        double room = (width - reserved) / Math.Max(1, scale);
        return (room >= 185, room >= 185 ? 21 : room >= 163 ? 19 : Math.Clamp(Math.Floor(room / 7), 14, 17));
    }

    // Keep the full action name on the accessible button, even when only an icon will fit.
    internal static DashboardLinkPresentation LinkPresentation(DashboardLinkStyle style, double width, double scale)
    {
        if (style == DashboardLinkStyle.Icons) return DashboardLinkPresentation.Icons;
        double cell = (width - 10) / 3;
        double text = 69 * Math.Max(1, scale);
        return cell < text + 6 ? DashboardLinkPresentation.Icons
            : cell < text + 32 ? DashboardLinkPresentation.Text : DashboardLinkPresentation.Both;
    }

    internal static string Label(DashboardLink link) => link switch
    {
        DashboardLink.MealPlan => "Meal plan",
        DashboardLink.Shopping => "Shopping list",
        DashboardLink.NewRecipe => "New recipe",
        DashboardLink.Goals => "Goal calendar",
        DashboardLink.Recap => "Weekly recap",
        _ => link.ToString()
    };

    internal DashboardLink[] MoreLinks => Enum.GetValues<DashboardLink>()
        .Where(link => LinkStyle == DashboardLinkStyle.MoreOnly || !Links.Contains(link)).ToArray();

    // Presets only arrange existing controls. They never connect a watch or change a health profile.
    internal static DashboardSettings Preset(DashboardPreset preset) => preset switch
    {
        DashboardPreset.Nutrition => new(),
        DashboardPreset.Minimal => new()
        {
            CompactSummary = true, HideActivity = true, HideGreeting = true,
            LinkStyle = DashboardLinkStyle.MoreOnly, Hidden = [DashboardShortcut.Fasting, DashboardShortcut.CopyDay]
        },
        DashboardPreset.Fitness => new()
        {
            Sections = [DashboardSection.Connected, DashboardSection.Nutrition, DashboardSection.Fasting, DashboardSection.Advisor],
            Links = [DashboardLink.Workouts, DashboardLink.Goals, DashboardLink.Recap],
            WatchStyle = DashboardWatchStyle.Compact, CompactSummary = true
        },
        DashboardPreset.Health => new()
        {
            Sections = [DashboardSection.Advisor, DashboardSection.Connected, DashboardSection.Nutrition, DashboardSection.Fasting],
            Links = [DashboardLink.Recap, DashboardLink.Goals, DashboardLink.Recipes],
            AdvisorAlerts = true, CompactSummary = true, WatchStyle = DashboardWatchStyle.Compact
        },
        DashboardPreset.Kitchen => new()
        {
            NextMealCard = true, KitchenCard = true,
            Links = [DashboardLink.Recipes, DashboardLink.Pantry, DashboardLink.Shopping]
        },
        _ => throw new ArgumentOutOfRangeException(nameof(preset))
    };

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

    // Expanding a meal saved the old default order too. Preserve deliberate arrangements.
    internal DashboardSettings UpgradeShortcuts() =>
        !ShortcutsCustomized && !WaterInShortcutRow && Hidden.Length == 0 && Order.SequenceEqual(Enum.GetValues<DashboardShortcut>())
            ? this with { Order = new DashboardSettings().Order } : this;

    // These single-line actions have fixed horizontal slots. Grow their text with
    // Android's font setting up to the space available, keeping the full label.
    internal static double ActionTextSize(double width, double scale, double normal, double ems) =>
        Math.Clamp(Math.Floor((width - 5) / ems), 10, normal * Math.Max(1, scale));

    internal DashboardShortcut[] Visible(double width, double scale = 1)
    {
        // Leave space for More and for the water total with a four-digit goal.
        double available = width - 44;
        var result = new List<DashboardShortcut>();
        foreach (var item in Order.Except(Hidden))
        {
            if (item == DashboardShortcut.Water && !WaterInShortcutRow) continue;
            double waterSpace = Math.Clamp(144 * scale, 144, Math.Max(144, width - 48));
            double required = (item == DashboardShortcut.Water ? waterSpace : 44) + 4;
            if (available < required) break;
            result.Add(item);
            available -= required;
        }
        return result.ToArray();
    }
}
