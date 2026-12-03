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

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [PdfRenderWorker.Argument])
        {
            Task.Run(PdfRenderWorker.RunAsync).GetAwaiter().GetResult();
            return 0;
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
