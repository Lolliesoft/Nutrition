namespace CalorieContext.Mobile;

public partial class App : Application
{
    internal const string AppearanceModeKey = "appearance_mode";
    internal const string ReviewThresholdKey = "target_review_kcal";
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog = new(FileSystem.OpenAppPackageFileAsync);

    internal BrandPalette Palette { get; private set; }

    public App()
    {
        InitializeComponent();
        Palette = LauncherIcons.GetPalette();
        UserAppTheme = Preferences.Default.Get(AppearanceModeKey, "") switch
        {
            nameof(AppTheme.Light) => AppTheme.Light,
            nameof(AppTheme.Dark) => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };
        ApplyAppearance(RequestedTheme);
        RequestedThemeChanged += (_, args) => ApplyAppearance(args.RequestedTheme);
        diary = OpenDiary(Android.App.Application.Context);
    }

    internal static DiaryStore OpenDiary(Android.Content.Context context)
    {
        var directory = context.NoBackupFilesDir?.AbsolutePath ?? FileSystem.AppDataDirectory;
        var threshold = (TargetReviewThreshold)Preferences.Default.Get(ReviewThresholdKey, -1);
        return new DiaryStore(Path.Combine(directory, "diary.sqlite"))
        {
            ReviewThreshold = Enum.IsDefined(threshold) ? threshold : null
        };
    }

    internal RecipeShare? PendingRecipe { get; set; }

    internal async Task OpenSharedRecipeAsync(RecipeShare share)
    {
        if (Windows.FirstOrDefault()?.Page is not NavigationPage navigation) return;
        if (navigation.Navigation.ModalStack.Count > 0 && navigation.CurrentPage is { } covered)
        {
            // Preserve an open note or quick-add action and resume sharing when it closes.
            covered.Appearing += Resume;
            void Resume(object? sender, EventArgs e)
            {
                covered.Appearing -= Resume;
                covered.Dispatcher.Dispatch(async () => await OpenSharedRecipeAsync(share));
            }
            return;
        }
        if (!await PremiumAccess.RequireAsync(navigation.CurrentPage, PremiumFeature.Recipes)) return;
        if (navigation.CurrentPage is not RecipeLibraryPage)
            await navigation.PushAsync(new RecipeLibraryPage(diary, catalog, DailyNavigation.Today, null, EntryDestination.Diary), false);
        await navigation.PushAsync(new RecipeImportPage(diary, catalog, shared: share));
    }

    internal async Task OpenBackupAsync()
    {
        if (Windows.FirstOrDefault()?.Page is not NavigationPage navigation || navigation.Navigation.ModalStack.Count > 0 ||
            navigation.CurrentPage is WelcomePage or BackupExportPage or BackupRestorePage or BackupImportPage) return;
        if (BackupReminders.Days != 0 && BackupReminders.Allowed && PremiumAccess.Allows(PremiumFeature.ExportAndroid))
            await navigation.PushAsync(new BackupExportPage(diary));
    }

    internal async Task OpenPantryDatesAsync()
    {
        if (Windows.FirstOrDefault()?.Page is not NavigationPage navigation || navigation.Navigation.ModalStack.Count > 0)
            return;
        if (!await PremiumAccess.RequireAsync(navigation.CurrentPage, PremiumFeature.Pantry)) return;
        if (navigation.CurrentPage is KitchenPage kitchen)
            await kitchen.ShowDatesAsync();
        else
            await navigation.PushAsync(new KitchenPage(diary, catalog, DailyNavigation.Today, dates: true));
    }

    internal async Task OpenHealthScheduleAsync()
    {
        // A notification about an existing event must always open its schedule. Editing is gated there.
        if (PremiumAccess.Allows(PremiumFeature.Diary) &&
            Windows.FirstOrDefault()?.Page is NavigationPage navigation && navigation.Navigation.ModalStack.Count == 0
            && navigation.CurrentPage is not HealthSchedulePage)
            await navigation.PushAsync(new HealthSchedulePage(diary));
    }

    internal void SelectPalette(BrandPalette palette)
    {
        if (palette == Palette)
            return;

        LauncherIcons.Select(Palette, palette);
        Palette = palette;
        ApplyAppearance(RequestedTheme);
        if (Platform.CurrentActivity is MainActivity activity)
            activity.SetTaskPalette(palette);
        _ = HomeWidgets.RefreshAsync();
    }

    internal void SelectThemeMode(AppTheme mode)
    {
        Preferences.Default.Set(AppearanceModeKey, mode.ToString());
        UserAppTheme = mode;
        _ = HomeWidgets.RefreshAsync();
    }

    private DailyNavigation? daily;
    internal ConnectedHealth? HealthConnection => daily?.Connection;

    internal Task OpenWidgetAsync(string destination) => daily?.OpenWidgetAsync(destination) ?? Task.CompletedTask;

    protected override Window CreateWindow(IActivationState? activationState)
    {
        daily = new DailyNavigation(diary, catalog);
        return daily.CreateWindow();
    }

    internal async Task OpenWeeklyRecapAsync(DateOnly end)
    {
        if (Windows.FirstOrDefault()?.Page is not NavigationPage window || daily == null ||
            window.Navigation.ModalStack.Count > 0 || window.CurrentPage is WelcomePage) return;
        var page = window.CurrentPage;
        if (!await PremiumAccess.RequireAsync(page, PremiumFeature.Progress)) return;
        try
        {
            var report = await Task.Run(() => diary.ReadRecapWeek(end, completed: true));
            if (window.CurrentPage == page && window.Navigation.ModalStack.Count == 0 &&
                PremiumAccess.Allows(PremiumFeature.Progress))
                await window.PushAsync(new WeeklyReportPage(report, diary, daily));
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException)
        {
            if (window.CurrentPage == page)
                await page.DisplayAlertAsync("Weekly recap", "Couldn’t load this week. Try again in Progress.", "OK");
        }
    }

    private void ApplyAppearance(AppTheme theme)
    {
        var (background, ring, primary) = Palette.GetColors();
        bool isDark = theme == AppTheme.Dark;
        var darkAccent = Palette.LightTile ? primary : background;
        var lightAccent = Palette.LightTile ? background : ring;
        var accent = isDark ? lightAccent : darkAccent;
        var page = isDark ? Mix(Color.FromArgb("#1B181C"), accent, 0.035f) : Mix(Colors.White, accent, 0.025f);
        var card = isDark ? Mix(page, accent, 0.065f) : Colors.White;
        var lightText = Palette.LightTile ? background : primary;
        var onAccent = isDark ? (Color)Resources["Ink"] : lightText;

        (page, card, accent, onAccent) = (Palette.Key, isDark) switch
        {
            ("cyber_yellow", false) => (Color.FromArgb("#FFFBEA"), Color.FromArgb("#FFFEF5"), Color.FromArgb("#880425"), Colors.White),
            ("cyber_yellow", true) => (Colors.Black, Color.FromArgb("#100B0F"), ring, Colors.Black),
            ("neon_synth", false) => (Color.FromArgb("#F3EEFF"), Color.FromArgb("#FCFAFF"), Color.FromArgb("#001EFF"), Colors.White),
            ("neon_synth", true) => (Color.FromArgb("#21183E"), Color.FromArgb("#1C1537"), ring, Color.FromArgb("#100B25")),
            _ => (page, card, accent, onAccent)
        };

        Resources["ToolbarBackground"] = background;
        Resources["ToolbarText"] = primary;
        Resources["ToolbarStroke"] = new SolidColorBrush(primary);
        Resources["ToolbarLogo"] = ImageSource.FromFile(Palette.Logo);
        // The dock uses the dark brand colour even for the two light launcher tiles.
        var dock = Mix(darkAccent, Colors.Black, Palette.Key == "terracotta" ? .22f : .02f);
        var depth = Mix(dock, Colors.Black, .26f);
        var highlight = Mix(lightAccent, Colors.White, Palette.Key == "terracotta" ? .28f : .06f);
        Resources["DockBackground"] = Gradient(dock, depth);
        Resources["DockInk"] = Mix(Colors.White, dock, .10f);
        Resources["DockSelected"] = highlight;
        Resources["DockPill"] = highlight.WithAlpha(.14f);
        Resources["DockDepth"] = depth;
        Resources["DockDiamond"] = Gradient(Mix(highlight, Colors.White, .36f), highlight);
        Resources["BrushTip"] = isDark ? darkAccent : ring;
        Resources["HydrationSurface"] = Mix(card, Color.FromArgb("#229CD7"), isDark ? 0.18f : 0.095f);
        Resources["HydrationInk"] = Color.FromArgb(isDark ? "#7EDBFF" : "#137AA7");
        Resources["Accent"] = accent;
        Resources["AccentText"] = onAccent;
        Resources["AccentStroke"] = new SolidColorBrush(accent);
        Resources["PageSurface"] = page;
        Resources["CardSurface"] = card;
        Resources["AccentSurface"] = Mix(page, accent, isDark ? 0.16f : 0.085f);
        Resources["WaterSurface"] = Mix(page, Color.FromArgb("#398994"), isDark ? 0.23f : 0.10f);
        Resources["WaterAccent"] = Color.FromArgb(isDark ? "#A8DDE3" : "#285F68");
        Resources["HealthInfo"] = Color.FromArgb(isDark ? "#9ACFFF" : "#125CA6");
        Resources["InactiveTab"] = Color.FromArgb(isDark ? "#36373D" : "#EDEDF0");
        Resources["InactiveTabText"] = Color.FromArgb(isDark ? "#B4B5BC" : "#666770");
        Resources["HealthAlert"] = Color.FromArgb(isDark ? "#FFABB9" : "#AD263A");
        Resources["CardStroke"] = new SolidColorBrush(Mix(card, accent, isDark ? 0.27f : 0.18f));
        Resources["Divider"] = Mix(card, accent, isDark ? 0.22f : 0.11f);
        Resources["ProgressTrack"] = Mix(card, accent, isDark ? 0.33f : 0.24f);
        Resources["OverTarget"] = DashboardBar.OverTarget;
        Resources["ProteinFill"] = Color.FromArgb(isDark ? "#9CC8A9" : "#507460");
        Resources["CarbsFill"] = Color.FromArgb(isDark ? "#E7B873" : "#A66C22");
        Resources["FatFill"] = Color.FromArgb(isDark ? "#D4A8CD" : "#885685");
        Resources["MealTotalsSurface"] = Mix(card, accent, isDark ? 0.16f : 0.10f);
        Resources["MealProteinText"] = Color.FromArgb(isDark ? "#A9E8C3" : "#285440");
        Resources["MealCarbsText"] = Color.FromArgb(isDark ? "#FFE2A8" : "#704510");
        Resources["MealFatText"] = Color.FromArgb(isDark ? "#F2B7EC" : "#703260");
    }

    private static LinearGradientBrush Gradient(Color from, Color to) => new()
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, .6),
        GradientStops = [new GradientStop(from, 0), new GradientStop(to, 1)]
    };

    private static Color Mix(Color surface, Color accent, float amount) => new(
        surface.Red + (accent.Red - surface.Red) * amount,
        surface.Green + (accent.Green - surface.Green) * amount,
        surface.Blue + (accent.Blue - surface.Blue) * amount);
}
