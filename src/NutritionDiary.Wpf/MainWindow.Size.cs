using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace NutritionDiary.Wpf;

internal sealed record MainWindowSize(double Width, double Height, bool Maximized = false)
{
    internal bool IsValid => double.IsFinite(Width) && Width > 0 && double.IsFinite(Height) && Height > 0;

    internal static MainWindowSize? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var size = JsonSerializer.Deserialize<MainWindowSize>(File.ReadAllText(path));
            return size is { IsValid: true } ? size : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal void Save(string path)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

public partial class MainWindow
{
    private readonly MainWindowSize openingWindowSize;
    private readonly string windowSizePath;
    private Size initialRestoreSize = Size.Empty;
    private bool lastVisibleStateMaximized;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var available = StartupWorkArea();
        if (!available.IsEmpty && available.Width > 0 && available.Height > 0)
        {
            MinWidth = Math.Min(MinWidth, available.Width);
            MinHeight = Math.Min(MinHeight, available.Height);
            Width = Math.Clamp(openingWindowSize.Width, MinWidth, available.Width);
            Height = Math.Clamp(openingWindowSize.Height, MinHeight, available.Height);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = available.Left + (available.Width - Width) / 2;
            Top = available.Top + (available.Height - Height) / 2;
        }
        else
        {
            Width = Math.Max(MinWidth, openingWindowSize.Width);
            Height = Math.Max(MinHeight, openingWindowSize.Height);
        }

        var bounds = RestoreBounds;
        initialRestoreSize = bounds.IsEmpty ? new Size(Width, Height) : bounds.Size;
        lastVisibleStateMaximized = openingWindowSize.Maximized;
        if (lastVisibleStateMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized)
            lastVisibleStateMaximized = WindowState == WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || initialRestoreSize.IsEmpty) return;

        var bounds = RestoreBounds;
        if (bounds.IsEmpty) return;

        // Keep the preferred size when this session only fitted it to a smaller display.
        bool resized = Math.Abs(bounds.Width - initialRestoreSize.Width) > .5 || Math.Abs(bounds.Height - initialRestoreSize.Height) > .5;
        bool maximized = WindowState == WindowState.Minimized ? lastVisibleStateMaximized : WindowState == WindowState.Maximized;
        var size = resized ? new MainWindowSize(bounds.Width, bounds.Height, maximized)
            : openingWindowSize with { Maximized = maximized };
        if (!size.IsValid || size == openingWindowSize) return;

        try { size.Save(windowSizePath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private Rect StartupWorkArea()
    {
        const uint defaultToNearest = 2;
        var handle = new WindowInteropHelper(this).Handle;
        var monitor = MonitorFromWindow(handle, defaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var target = HwndSource.FromHwnd(handle)?.CompositionTarget;
        if (target is null || monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return SystemParameters.WorkArea;

        var work = info.WorkArea;
        var fromPixels = target.TransformFromDevice;
        return new Rect(fromPixels.Transform(new Point(work.Left, work.Top)),
            fromPixels.Transform(new Point(work.Right, work.Bottom)));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr windowHandle, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect MonitorArea;
        internal NativeRect WorkArea;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }
}
