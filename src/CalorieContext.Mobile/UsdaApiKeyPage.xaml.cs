namespace CalorieContext.Mobile;

public partial class UsdaApiKeyPage : ContentPage
{
    private const string StorageKey = "usda_fooddata_central_api_key";
    private bool busy;

    public UsdaApiKeyPage()
    {
        InitializeComponent();
        KeyInput.MaxLength = UsdaBrandedClient.KeyLengthLimit;
    }

    internal static Task<string?> ReadKeyAsync() => SecureStorage.Default.GetAsync(StorageKey);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await UpdateKeyAsync();
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        string key = KeyInput.Text?.Trim() ?? "";
        if (!UsdaBrandedClient.ValidKey(key))
        {
            ShowStatus(key.Length == 0 ? "Enter your FoodData Central API key." : "Check the key and remove any spaces or extra characters.");
            return;
        }
        await UpdateKeyAsync(() => SecureStorage.Default.SetAsync(StorageKey, key));
    }

    private async void RemoveClicked(object? sender, EventArgs e) => await UpdateKeyAsync(() =>
    {
        SecureStorage.Default.Remove(StorageKey);
        return Task.CompletedTask;
    });

    private async Task UpdateKeyAsync(Func<Task>? update = null)
    {
        if (busy)
            return;
        busy = true;
        SaveKey.IsEnabled = RemoveKey.IsEnabled = false;
        try
        {
            if (update is not null)
            {
                await update();
                KeyInput.Text = null;
                KeyInput.Unfocus();
            }
            bool hasKey = await ReadKeyAsync() is { Length: > 0 };
            RemoveKey.IsVisible = hasKey;
            ShowStatus(hasKey ? "API key saved on this device." : "No USDA API key is saved.");
        }
        catch (Exception)
        {
            RemoveKey.IsVisible = true;
            ShowStatus("Secure storage could not be accessed. Try removing the key or saving it again.");
        }
        finally
        {
            SaveKey.IsEnabled = RemoveKey.IsEnabled = true;
            busy = false;
        }
    }

    private async void SignupClicked(object? sender, EventArgs e)
    {
        if (!await Browser.Default.OpenAsync(new Uri("https://fdc.nal.usda.gov/api-key-signup/"), BrowserLaunchMode.External))
            ShowStatus("Open the USDA FoodData Central API signup page in your browser.");
    }

    private void ShowStatus(string message)
    {
        KeyStatus.Text = message;
        SemanticScreenReader.Default.Announce(message);
    }
}
