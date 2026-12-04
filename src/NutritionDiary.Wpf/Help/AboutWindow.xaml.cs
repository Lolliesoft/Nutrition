using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NutritionDiary.Wpf;

internal sealed partial class AboutWindow : Window
{
    private const int FrameSize = 144;
    private const int Columns = 7;
    private const int FrameCount = 35;
    private const int FrameMilliseconds = 40;
    private readonly BitmapImage frames = new(new Uri("pack://application:,,,/CalorieContext;component/Assets/caloriecontext-heartbeat-frames.png"));
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameMilliseconds) };
    private readonly Stopwatch elapsed = new();

    internal AboutWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        VersionLabel.Text = $"Windows version {App.Version}";
        ShowFrame(0);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Window_Loaded;
        if (!SystemParameters.ClientAreaAnimation) return;

        timer.Tick += AdvanceFrame;
        elapsed.Start();
        timer.Start();
    }

    private void AdvanceFrame(object? sender, EventArgs e)
    {
        int frame = (int)Math.Min(elapsed.ElapsedMilliseconds / FrameMilliseconds, FrameCount - 1);
        ShowFrame(frame);
        if (frame == FrameCount - 1) timer.Stop();
    }

    private void ShowFrame(int frame)
    {
        var bounds = new Int32Rect(frame % Columns * FrameSize, frame / Columns * FrameSize, FrameSize, FrameSize);
        BrandIcon.Source = new CroppedBitmap(frames, bounds);
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        timer.Stop();
        timer.Tick -= AdvanceFrame;
    }
}
