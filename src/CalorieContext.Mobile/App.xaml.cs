namespace CalorieContext.Mobile;

public partial class App : Application
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog = new();

    public App()
    {
        InitializeComponent();
        var directory = Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath
            ?? FileSystem.AppDataDirectory;
        diary = new DiaryStore(Path.Combine(directory, "diary.sqlite"));
    }

    protected override Window CreateWindow(IActivationState? activationState) => new(
        new NavigationPage(new DiaryPage(diary, catalog))
        {
            BarBackgroundColor = (Color)Resources["Plum"],
            BarTextColor = Colors.White
        });
}
