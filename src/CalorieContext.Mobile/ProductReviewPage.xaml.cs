using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProductReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly SavedProduct product;
    private readonly Action onChanged;
    private bool busy;

    internal ProductReviewPage(DiaryStore diary, SavedProduct product, bool needsSave, Action onChanged)
    {
        this.diary = diary;
        this.product = product;
        this.onChanged = onChanged;
        InitializeComponent();
        Title = needsSave ? "Review product" : "Saved product";
        ProductName.Text = product.Name;
        ManufacturingCountry.Text = product.ManufacturingBadge;
        ManufacturingCountry.IsVisible = product.HasCanadianManufacturing;
        Attribution.Text = OpenFoodFactsClient.Attribution;
        Instruction.IsVisible = SaveButton.IsVisible = needsSave;
        Facts.ShowPortion(product.Serving, product.Nutrition);
        IngredientText.Text = NutritionDetails.NormalizeIngredients(product.Nutrition.Details.Ingredients);
        IngredientsSection.IsVisible = IngredientText.Text is not null;
        if (!needsSave)
        {
            var remove = new ToolbarItem { Text = "Remove from Foods", Order = ToolbarItemOrder.Secondary };
            remove.Clicked += RemoveClicked;
            ToolbarItems.Add(remove);
        }
    }

    private async void SaveClicked(object? sender, EventArgs e) =>
        await UpdateAsync(() => diary.SaveProduct(product, editing: false));

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (!busy && await DisplayAlertAsync("Remove from Foods?", product.Name, "Remove", "Cancel"))
            await UpdateAsync(() => diary.DeleteProduct(product.Barcode, ProductSource.OpenFoodFacts));
    }

    private async Task UpdateAsync(Action update)
    {
        if (busy)
            return;
        busy = true;
        SaveButton.IsEnabled = false;
        try
        {
            await Task.Run(update);
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
            {
                await Navigation.PopAsync();
                onChanged();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The saved product could not be updated. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
            busy = false;
        }
    }

    private async void SourceClicked(object? sender, EventArgs e) => await OpenLinkAsync(OpenFoodFactsClient.SourceUri(product.Barcode));

    private async void LicenseClicked(object? sender, EventArgs e) =>
        await OpenLinkAsync(new Uri("https://opendatacommons.org/licenses/odbl/1-0/"));

    private async Task OpenLinkAsync(Uri link)
    {
        if (!await Browser.Default.OpenAsync(link, BrowserLaunchMode.External))
            ShowStatus("Open this link from an installed web browser.");
    }

    private void ShowStatus(string message)
    {
        Status.Text = message;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
