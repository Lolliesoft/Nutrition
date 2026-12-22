using CalorieContext.Core;
using ZXing.Net.Maui;

namespace CalorieContext.Mobile;

public partial class BarcodeFrame : ContentView
{
    private const string ScanGuideAnimation = "BarcodeScanGuide";
    private int generation;
    private string? blocked;
    private int dispatchPending;
    private Window? activeWindow;
    private bool resume;
    private IDispatcherTimer? help;
    private string? lastHint;
    internal event Action<string>? Detected;

    public BarcodeFrame()
    {
        InitializeComponent();
        Reader.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormat.UpcA | BarcodeFormat.UpcE | BarcodeFormat.Ean8 | BarcodeFormat.Ean13 | BarcodeFormat.Itf,
            AutoRotate = true,
            Multiple = true
        };
        Loaded += (_, _) =>
        {
            if (activeWindow != null || Window == null) return;
            activeWindow = Window;
            activeWindow.Stopped += Stopped;
            activeWindow.Resumed += Resumed;
        };
        Unloaded += (_, _) =>
        {
            if (activeWindow == null) return;
            activeWindow.Stopped -= Stopped;
            activeWindow.Resumed -= Resumed;
            activeWindow = null;
            Pause();
        };
    }

    private void Stopped(object? sender, EventArgs e)
    {
        if (!Reader.IsDetecting) return;
        Pause();
        resume = true;
    }

    private async void Resumed(object? sender, EventArgs e)
    {
        if (!resume) return;
        var permission = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (!resume || activeWindow == null) return;
        if (permission == PermissionStatus.Granted) Start(blocked);
        else ShowHint("Camera access is off. Enter the printed number instead.");
    }

    private void ShowHint(string message)
    {
        if (message == lastHint) return;
        ScanHint.Text = lastHint = message;
        ScanHint.IsVisible = true;
    }

    internal void Start(string? previous = null)
    {
        Pause();
        Volatile.Write(ref blocked, GlobalTradeItemNumber.Normalize(previous));
        Reader.IsDetecting = true;
        var request = generation;
        help = Dispatcher.CreateTimer();
        help.IsRepeating = false;
        help.Interval = TimeSpan.FromSeconds(8);
        help.Tick += (_, _) =>
        {
            if (generation == request && Reader.IsDetecting && lastHint == null)
                ShowHint("Try more light or enter the printed number.");
        };
        help.Start();
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || Android.Animation.ValueAnimator.AreAnimatorsEnabled())
        {
            var sweep = new Animation(position => ScanLine.TranslationY = 9 + 86 * (1 - Math.Abs(2 * position - 1)));
            sweep.Commit(ScanLine, ScanGuideAnimation, rate: 32, length: 2600, repeat: () => true);
        }
    }

    internal void Pause()
    {
        Interlocked.Increment(ref generation);
        resume = false;
        help?.Stop();
        help = null;
        ScanHint.IsVisible = false;
        lastHint = null;
        Reader.IsDetecting = false;
        ScanLine.AbortAnimation(ScanGuideAnimation);
        ScanLine.TranslationY = 52;
    }

    internal void Close()
    {
        Pause();
        Reader.Handler?.DisconnectHandler();
    }

    private void BarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        int current = Volatile.Read(ref generation);
        if (Volatile.Read(ref dispatchPending) != 0) return;
        var (result, hint) = BarcodeLookup.SelectFrame(e.Results.Select(ReadProductCode), Volatile.Read(ref blocked));
        if (result == null && (hint == null || hint == Volatile.Read(ref lastHint))) return;
        if (Interlocked.CompareExchange(ref dispatchPending, 1, 0) != 0) return;
        if (!Dispatcher.Dispatch(() =>
        {
            try
            {
                if (current != generation || !Reader.IsDetecting) return;
                if (hint != null) { ShowHint(hint); return; }
                if (result == null || GlobalTradeItemNumber.Normalize(result) == blocked) return;
                Pause();
                Detected?.Invoke(result);
            }
            finally { Volatile.Write(ref dispatchPending, 0); }
        })) Volatile.Write(ref dispatchPending, 0);
    }

    private static string? ReadProductCode(BarcodeResult result)
    {
        string? code = result.Format switch
        {
            BarcodeFormat.UpcA or BarcodeFormat.Ean8 or BarcodeFormat.Ean13 => result.Value,
            BarcodeFormat.Itf when result.Value is { Length: 14 } => result.Value,
            BarcodeFormat.UpcE when result.Value is { Length: 8 } expanded && expanded[0] is '0' or '1'
                && expanded.All(char.IsAsciiDigit) => ZXing.OneD.UPCEReader.convertUPCEtoUPCA(expanded),
            _ => null
        };
        return code;
    }
}
