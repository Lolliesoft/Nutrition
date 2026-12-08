using CalorieContext.Core;
using ZXing.Net.Maui;

namespace CalorieContext.Mobile;

public partial class BarcodeCameraPage : ContentPage
{
    private const string ScanGuideAnimation = "BarcodeScanGuide";
    private readonly Func<string, Task> useBarcode;
    private bool closing;

    internal BarcodeCameraPage(Func<string, Task> useBarcode)
    {
        this.useBarcode = useBarcode;
        InitializeComponent();
        Reader.Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormat.UpcA | BarcodeFormat.UpcE | BarcodeFormat.Ean8 | BarcodeFormat.Ean13 | BarcodeFormat.Itf,
            AutoRotate = true,
            Multiple = false
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Reader.IsVisible = true;
        Reader.IsDetecting = true;
        if (!OperatingSystem.IsAndroidVersionAtLeast(26) || Android.Animation.ValueAnimator.AreAnimatorsEnabled())
        {
            var sweep = new Animation(position => ScanLine.TranslationY = 9 + 86 * (1 - Math.Abs(2 * position - 1)));
            sweep.Commit(ScanLine, ScanGuideAnimation, rate: 32, length: 2600, repeat: () => true);
        }
    }

    protected override void OnDisappearing()
    {
        Reader.IsDetecting = false;
        Reader.IsVisible = false;
        ScanLine.AbortAnimation(ScanGuideAnimation);
        ScanLine.TranslationY = 52;
        base.OnDisappearing();
    }

    private void BarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        if (e.Results.Select(ReadProductCode).FirstOrDefault(code => code is not null) is string result)
            Dispatcher.Dispatch(async () => await CloseAsync(result));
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

    private async void CancelClicked(object? sender, EventArgs e) => await CloseAsync(null);

    private async Task CloseAsync(string? code)
    {
        if (closing || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            return;
        closing = true;
        Reader.IsDetecting = false;
        await Navigation.PopAsync();
        if (code is not null)
            await useBarcode(code);
    }
}
