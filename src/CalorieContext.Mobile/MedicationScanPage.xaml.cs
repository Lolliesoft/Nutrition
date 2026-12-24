using Android.Gms.Extensions;
using Microsoft.Data.Sqlite;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using RecognizedText = Xamarin.Google.MLKit.Vision.Text.Text;

namespace CalorieContext.Mobile;

public partial class MedicationScanPage : ContentPage
{
    private readonly DiaryStore diary;
    // A printed number can identify the item while its retail barcode becomes
    // the local shortcut. Never send both identifiers in a lookup.
    private string? barcode;
    private MedicationPackageCode? selected;
    private CancellationTokenSource? search;
    private bool busy;
    private bool Active => Navigation.NavigationStack.LastOrDefault() == this;

    internal MedicationScanPage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
        CodeInput.TextChanged += InputChanged;
        ProfileKeyboard.Attach(this, PageScroll);
    }

    protected override void OnDisappearing()
    {
        search?.Cancel();
        base.OnDisappearing();
    }

    private async Task RunAsync(Func<Task> work)
    {
        if (busy || !Active || !await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner)) return;
        busy = true;
        CodeInput.Unfocus();
        Inputs.IsEnabled = Choices.IsEnabled = ClearBarcode.IsEnabled = false;
        try { await work(); }
        catch (OperationCanceledException)
        {
            if (Active) Show("Lookup cancelled. You can still enter the item manually.");
        }
        catch (PermissionException)
        {
            CameraSettings.IsVisible = true;
            Show("Allow camera access in Settings, choose a photo or type the number.");
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Show(error is InvalidOperationException ? error.Message : "Couldn’t check your saved items. Try again.");
        }
        catch (Exception error) when (error is IOException or HttpRequestException or UnauthorizedAccessException
            or FeatureNotSupportedException or Java.Lang.Exception)
        {
            Show("Couldn’t complete the scan or lookup. Try again or enter the item manually.");
        }
        finally
        {
            Inputs.IsEnabled = Choices.IsEnabled = ClearBarcode.IsEnabled = true;
            busy = false;
        }
    }

    private void Show(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
        if (Active) SemanticScreenReader.Default.Announce(message);
    }

    private void ResetResults()
    {
        selected = null;
        Results.Clear();
        Results.IsVisible = Online.IsVisible = Status.IsVisible = false;
        Manual.IsVisible = true;
        Retained.IsVisible = Link.IsVisible = barcode != null;
        RetainedText.Text = barcode == null ? "" : $"Barcode to link\n{MedicationPackageCode.RetailDigits(barcode)}";
    }

    private void InputChanged(object? sender, TextChangedEventArgs e)
    {
        if (!busy) ResetResults();
    }

    private void ClearClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        barcode = null;
        CodeInput.Text = "";
        ResetResults();
    }

    private async void BarcodeClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (!ZXing.Net.Maui.BarcodeScanning.IsSupported)
        {
            Show("Camera scanning isn’t available. Type the barcode or scan the printed number.");
            return;
        }
        CameraSettings.IsVisible = false;
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            throw new PermissionException("Camera access is off.");
        if (Active && await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner))
            await Navigation.PushAsync(new BarcodeCameraPage(value =>
                RunAsync(() => CheckAsync(MedicationPackageCode.Barcode(value)))));
    });

    private void CameraSettingsClicked(object? sender, EventArgs e) => AppInfo.Current.ShowSettingsUI();

    private async void PrintedClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        const string take = "Take photo", choose = "Choose photo";
        string[] options = MediaPicker.Default.IsCaptureSupported ? [take, choose] : [choose];
        string? choice = await DisplayActionSheetAsync("Photograph the DIN, NPN or NDC", "Cancel", null, options);
        if (choice != take && choice != choose || !Active) return;
        CameraSettings.IsVisible = false;
        Show("Reading the printed number on this phone…");
        var codes = await AndroidFoodPhoto.ReadAsync(choice == take, 2800, ReadPrintedCodesAsync);
        if (!Active) return;
        Status.IsVisible = false;
        if (codes == null) return;
        if (codes.Length == 0)
        {
            Show("No DIN, NPN or NDC found. Try a closer photo or type the number.");
            return;
        }
        int index = 0;
        if (codes.Length > 1)
        {
            var names = codes.Select(CodeLabel).ToArray();
            index = Array.IndexOf(names, await DisplayActionSheetAsync("Choose the number on your package", "Cancel", null, names));
            if (index < 0 || !Active) return;
        }
        await CheckAsync(codes[index]);
    });

    private static async Task<MedicationPackageCode[]> ReadPrintedCodesAsync(Android.Graphics.Bitmap image, int rotation)
    {
        using var input = InputImage.FromBitmap(image, rotation);
        using var reader = TextRecognition.GetClient(TextRecognizerOptions.DefaultOptions);
        try
        {
            using var request = reader.Process(input);
            using var result = await request.AsAsync<RecognizedText>();
            var lines = result.TextBlocks.SelectMany(block => block.Lines)
                .Select(line => string.Join(" ", line.Elements.Select(word => word.Text)));
            return MedicationPackageCode.FromLabel(string.Join("\n", lines));
        }
        finally { reader.Close(); }
    }

    private static string CodeLabel(MedicationPackageCode code) => code.Kind switch
    {
        PackageCodeKind.Din => $"DIN {code.Value}",
        PackageCodeKind.Npn => $"NPN {code.Value}",
        PackageCodeKind.Ndc => $"NDC {code.Value}",
        PackageCodeKind.Barcode => MedicationPackageCode.RetailDigits(code.Value),
        _ => code.Value
    };

    private async void CheckClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        var code = MedicationPackageCode.Parse(CodeInput.Text);
        if (code?.Kind == PackageCodeKind.CanadianNumber && MedicationPackageCode.Barcode(code.Value) is { } retail)
        {
            var choice = await DisplayActionSheetAsync("Which number did you enter?", "Cancel", null, "Barcode", "DIN or NPN");
            if (choice == "Barcode") code = retail;
            else if (choice != "DIN or NPN") return;
        }
        if (Active) await CheckAsync(code);
    });

    private async Task CheckAsync(MedicationPackageCode? code)
    {
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner)) return;
        if (code == null)
        {
            Show("Check the digits on your package. Enter a barcode, DIN, NPN or NDC.");
            return;
        }
        CodeInput.Text = CodeLabel(code);
        if (code.Kind == PackageCodeKind.Barcode) barcode = code.Value;
        ResetResults();
        if (barcode is { } pending && await Task.Run(() => diary.FindMedicationByBarcode(pending)) is { } saved)
        {
            if (!Active) return;
            barcode = null;
            ResetResults();
            Manual.IsVisible = false;
            Show("Already linked to a saved item. No diary entry was added.");
            Results.IsVisible = true;
            Results.Add(new Label { Text = saved.Name, FontSize = 19, FontAttributes = FontAttributes.Bold });
            Results.Add(ActionButton("Review saved item", () => Navigation.PushAsync(new MedicationEditorPage(diary, saved))));
            Results.Add(ActionButton("Back to saved items", () => Navigation.PopAsync()));
            return;
        }
        if (!Active) return;
        selected = code;
        Online.IsVisible = true;
        Show(code.Kind == PackageCodeKind.Barcode
            ? "No saved link. Look up the barcode online, scan the printed number or enter an item manually."
            : $"Check {CodeLabel(code)} against your package before looking it up.");
    }

    private async void ManualClicked(object? sender, EventArgs e) =>
        await RunAsync(() => Navigation.PushAsync(new MedicationEditorPage(diary, barcode, null)));

    private static string Sources(PackageCodeKind kind) => kind switch
    {
        PackageCodeKind.Din => "Health Canada’s Drug Product Database",
        PackageCodeKind.Npn => "Health Canada’s Licensed Natural Health Products Database",
        PackageCodeKind.CanadianNumber => "Health Canada’s drug and natural health product databases",
        PackageCodeKind.Ndc => "U.S. openFDA",
        _ => "U.S. openFDA and the NIH Dietary Supplement Label Database"
    };

    private void CancelClicked(object? sender, EventArgs e) => search?.Cancel();

    private async void LookupClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (selected is not { } code) return;
        var disclosure = $"Send {CodeLabel(code)} to {Sources(code.Kind)}?\n\nThis number can identify the product. " +
            "Only the product code is sent. Photos, profile information and diary entries stay on your device.";
        if (!await DisplayAlertAsync("Look up online?", disclosure, "Send code", "Cancel") || !Active) return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner)) return;
        Results.Clear();
        Results.IsVisible = false;
        Show("Checking public product records…");
        using var request = new CancellationTokenSource();
        search = request;
        CancelSearch.IsVisible = true;
        MedicationLookupResult result;
        try
        {
            result = await MedicationPackageLookup.FindAsync(code, request.Token);
            request.Token.ThrowIfCancellationRequested();
        }
        finally
        {
            search = null;
            CancelSearch.IsVisible = false;
        }
        if (!Active) return;
        if (result.Matches.Length == 0)
        {
            string next = code.Kind == PackageCodeKind.Barcode
                ? "Scan the printed DIN, NPN or NDC above, type it in or save the item manually."
                : "Check the printed number or save the item manually.";
            Show((result.Incomplete ? "Lookup incomplete. Try again. " : "No matching record. ") + next);
            return;
        }
        Show((result.Incomplete ? "Some sources were unavailable. " : "") +
            "Review the name, strength and form on the package before saving.");
        Results.IsVisible = true;
        foreach (var match in result.Matches)
        {
            var card = new VerticalStackLayout { Spacing = 7 };
            card.Add(new Label { Text = match.Name, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.CharacterWrap });
            if (!string.IsNullOrWhiteSpace(match.Details)) card.Add(new Label { Text = match.Details });
            var source = new Label { Text = $"{match.Source} · {match.Identifier}" };
            source.SetDynamicResource(StyleProperty, "Caption");
            card.Add(source);
            card.Add(ActionButton("Review package", () => Navigation.PushAsync(new MedicationEditorPage(diary, barcode, match))));
            var border = new Border { Content = card };
            border.SetDynamicResource(StyleProperty, "ReviewCard");
            Results.Add(border);
        }
        await PageScroll.ScrollToAsync(Status, ScrollToPosition.Start, true);
    });

    private Button ActionButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text, LineBreakMode = LineBreakMode.WordWrap, MinimumHeightRequest = 48 };
        button.Clicked += async (_, _) => await RunAsync(action);
        return button;
    }

    private async void LinkClicked(object? sender, EventArgs e) => await RunAsync(async () =>
    {
        if (barcode is not { } code) return;
        var items = await Task.Run(diary.ReadSavedMedications);
        if (!Active) return;
        if (items.Count == 0)
        {
            Show("No items saved yet. Enter this one manually or look it up online.");
            return;
        }
        Results.Clear();
        Results.IsVisible = true;
        Show("Choose the saved item that matches this package.");
        foreach (var item in items)
            Results.Add(ActionButton(item.HasAmount ? $"{item.Name} · {item.Amount}" : item.Name,
                () => LinkAsync(code, item)));
        await PageScroll.ScrollToAsync(Status, ScrollToPosition.Start, true);
    });

    private async Task LinkAsync(string code, SavedMedication item)
    {
        var previous = await Task.Run(() => diary.ReadMedicationBarcode(item.Id));
        string digits = MedicationPackageCode.RetailDigits(code);
        string message = previous == null ? $"Link barcode {digits} to {item.Name}?"
            : $"Replace barcode {MedicationPackageCode.RetailDigits(previous)} with {digits} for {item.Name}?";
        if (!Active || !await DisplayAlertAsync("Confirm package", message + "\n\nThis won’t log a dose.", "Link barcode", "Cancel") || !Active)
            return;
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.MedicationScanner)) return;
        await Task.Run(() => diary.LinkMedicationBarcode(item, code, previous));
        if (Active) await Navigation.PopAsync();
    }
}
