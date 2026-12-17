using CalorieContext.Core;
using ZXing.Net.Maui;

namespace CalorieContext.Mobile;

public partial class BarcodeFrame : ContentView
{
    private const string ScanGuideAnimation = "BarcodeScanGuide";
    private int generation;
    private string? blocked;
    internal event Action<string>? Detected;

    public BarcodeFrame()
    {
        InitializeComponent();
        Reader.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormat.UpcA | BarcodeFormat.UpcE | BarcodeFormat.Ean8 | BarcodeFormat.Ean13 | BarcodeFormat.Itf,
            AutoRotate = true,
            Multiple = false
        };
    }

    internal void Start(string? previous = null)
    {
        Pause();
        blocked = GlobalTradeItemNumber.Normalize(previous);
        Reader.IsDetecting = true;
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || Android.Animation.ValueAnimator.AreAnimatorsEnabled())
        {
            var sweep = new Animation(position => ScanLine.TranslationY = 9 + 86 * (1 - Math.Abs(2 * position - 1)));
            sweep.Commit(ScanLine, ScanGuideAnimation, rate: 32, length: 2600, repeat: () => true);
        }
    }

    internal void Pause()
    {
        Interlocked.Increment(ref generation);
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
        if (e.Results.Select(ReadProductCode).FirstOrDefault(code => code != null) is not string result) return;
        Dispatcher.Dispatch(() =>
        {
            if (current != generation || !Reader.IsDetecting || GlobalTradeItemNumber.Normalize(result) == blocked) return;
            Pause();
            Detected?.Invoke(result);
        });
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
        return GlobalTradeItemNumber.Normalize(code) is null ? null : code;
    }
}
