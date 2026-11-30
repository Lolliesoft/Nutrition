using System.IO;
using System.Windows;

namespace NutritionDiary.Wpf;

public partial class App : Application
{
    internal AppearanceManager Appearance { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        string dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NutritionDiaryRebuilt");
        Appearance = new AppearanceManager(this, Path.Combine(dataDirectory, "appearance.json"));
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Appearance?.Dispose();
        base.OnExit(e);
    }
}
