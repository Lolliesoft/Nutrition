namespace CalorieContext.Mobile;

public partial class App : Application
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog = new();

    internal BrandPalette Palette { get; private set; }

    public App()
    {
        InitializeComponent();
        Palette = LauncherIcons.GetPalette();
        ApplyAppearance(RequestedTheme);
        RequestedThemeChanged += (_, args) => ApplyAppearance(args.RequestedTheme);
        diary = OpenDiary(Android.App.Application.Context);
    }

    internal static DiaryStore OpenDiary(Android.Content.Context context)
    {
        var directory = context.NoBackupFilesDir?.AbsolutePath ?? FileSystem.AppDataDirectory;
        return new DiaryStore(Path.Combine(directory, "diary.sqlite"));
    }

    internal async Task OpenHealthScheduleAsync()
    {
        if (Windows.FirstOrDefault()?.Page is NavigationPage navigation && navigation.Navigation.ModalStack.Count == 0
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
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new DailyNavigation(diary, catalog).CreateWindow();

    private void ApplyAppearance(AppTheme theme)
    {
        var (background, ring, primary) = Palette.GetColors();
        bool isDark = theme == AppTheme.Dark;
        var darkAccent = Palette.LightTile ? primary : background;
        var lightAccent = Palette.LightTile ? background : ring;
        var accent = isDark ? lightAccent : darkAccent;
        var page = isDark ? Mix(Color.FromArgb("#1B181C"), accent, 0.035f) : Mix(Colors.White, accent, 0.025f);
        var card = isDark ? Mix(page, accent, 0.065f) : Colors.White;

        Resources["ToolbarBackground"] = background;
        Resources["ToolbarText"] = primary;
        Resources["ToolbarLogo"] = ImageSource.FromFile(Palette.Logo);
        Resources["Accent"] = accent;
        var lightText = Palette.LightTile ? background : primary;
        Resources["AccentText"] = isDark ? Resources["Ink"] : lightText;
        Resources["AccentStroke"] = new SolidColorBrush(accent);
        Resources["PageSurface"] = page;
        Resources["CardSurface"] = card;
        Resources["AccentSurface"] = Mix(page, accent, isDark ? 0.16f : 0.085f);
        Resources["WaterSurface"] = Mix(page, Color.FromArgb("#398994"), isDark ? 0.23f : 0.10f);
        Resources["WaterAccent"] = Color.FromArgb(isDark ? "#A8DDE3" : "#285F68");
        Resources["HealthInfo"] = Color.FromArgb(isDark ? "#9ACFFF" : "#125CA6");
        Resources["HealthAlert"] = Color.FromArgb(isDark ? "#FFABB9" : "#AD263A");
        Resources["CardStroke"] = new SolidColorBrush(Mix(card, accent, isDark ? 0.27f : 0.18f));
        Resources["Divider"] = Mix(card, accent, isDark ? 0.22f : 0.11f);
        Resources["ProgressTrack"] = Mix(card, accent, isDark ? 0.33f : 0.24f);
    }

    private static Color Mix(Color surface, Color accent, float amount) => new(
        surface.Red + (accent.Red - surface.Red) * amount,
        surface.Green + (accent.Green - surface.Green) * amount,
        surface.Blue + (accent.Blue - surface.Blue) * amount);
}
