using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class BarcodePage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private string? resolvedBarcode;
    private SavedProduct? product;
    private bool busy;

    internal BarcodePage(DiaryStore diary, DateOnly day, string? meal, EntryDestination destination)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        InitializeComponent();
        DiaryContext.Text = meal is null ? day.ToString("D") : $"{meal} · {day:D}";
        if (destination == EntryDestination.Draft)
            DiaryContext.Text = $"Draft for {DiaryContext.Text}";
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void BarcodeChanged(object? sender, TextChangedEventArgs e) => ClearResult();

    private async void LookUpClicked(object? sender, EventArgs e) => await LookupAsync();

    private async Task LookupAsync()
    {
        if (busy || !IsTopPage)
            return;
        BarcodeInput.Unfocus();
        ClearResult();
        if (GlobalTradeItemNumber.Normalize(BarcodeInput.Text) is not string barcode)
        {
            ShowStatus("Enter a valid UPC, EAN or GTIN from the package.");
            return;
        }

        busy = true;
        try
        {
            var saved = await Task.Run(() => diary.ReadSavedProduct(barcode));
            if (IsTopPage && GlobalTradeItemNumber.Normalize(BarcodeInput.Text) == barcode)
                ShowResult(barcode, saved);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (IsTopPage)
                ShowStatus("Saved products could not load. Try the lookup again.");
        }
        finally
        {
            busy = false;
        }
    }

    private async void ScanClicked(object? sender, EventArgs e) => await BeginScanAsync();

    internal async Task BeginScanAsync()
    {
        if (busy || !IsTopPage)
            return;
        BarcodeInput.Unfocus();
        if (!ZXing.Net.Maui.BarcodeScanning.IsSupported)
        {
            ShowStatus("This device can use the printed barcode number. Camera scanning is unavailable.");
            return;
        }

        busy = true;
        try
        {
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (!IsTopPage)
                return;
            if (permission != PermissionStatus.Granted)
            {
                ShowStatus("Allow camera access to scan, or enter the printed barcode above.");
                return;
            }

            await Navigation.PushAsync(new BarcodeCameraPage(UseScanAsync));
        }
        catch (FeatureNotSupportedException)
        {
            if (IsTopPage)
                ShowStatus("Enter the printed barcode to look up this product.");
        }
        finally
        {
            busy = false;
        }
    }

    private async Task UseScanAsync(string value)
    {
        BarcodeInput.Text = value;
        await LookupAsync();
    }

    private async void EditLabelClicked(object? sender, EventArgs e)
    {
        if (resolvedBarcode is string barcode)
            await OpenPageAsync(() => new ProductLabelPage(diary, barcode, product, updated => ShowResult(barcode, updated)));
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (product is { } saved)
            await OpenPageAsync(() => new EntryPage(diary, day, meal: meal, product: saved, destination: destination));
    }

    private async Task OpenPageAsync(Func<ContentPage> createPage)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            await Navigation.PushAsync(createPage());
        }
        finally
        {
            busy = false;
        }
    }

    private void ClearResult()
    {
        resolvedBarcode = null;
        product = null;
        NewLabelButton.IsVisible = false;
        MatchCard.IsVisible = false;
        Status.IsVisible = false;
    }

    private void ShowResult(string barcode, SavedProduct? saved)
    {
        resolvedBarcode = barcode;
        product = saved;
        NewLabelButton.IsVisible = saved is null;
        MatchCard.IsVisible = saved is not null;
        if (saved is null)
        {
            ShowStatus("No saved product matches this barcode.");
            return;
        }

        Status.IsVisible = false;
        ProductName.Text = saved.Name;
        LabelServing.Text = $"{saved.Serving} · {Nutrition.FormatCalories(saved.Nutrition.Calories)}";
        SemanticScreenReader.Default.Announce(saved.Name);
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
