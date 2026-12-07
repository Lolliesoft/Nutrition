using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProductLabelPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly SavedProduct? original;
    private readonly string barcode;
    private readonly Action<SavedProduct?> onSaved;
    private bool busy;

    internal ProductLabelPage(DiaryStore diary, string barcode, SavedProduct? original, Action<SavedProduct?> onSaved)
    {
        this.diary = diary;
        this.original = original;
        this.barcode = barcode;
        this.onSaved = onSaved;
        InitializeComponent();

        Barcode.Text = $"GTIN {barcode}";
        if (original is null)
            return;

        var remove = new ToolbarItem { Text = "Remove saved product", Order = ToolbarItemOrder.Secondary };
        remove.Clicked += RemoveClicked;
        ToolbarItems.Add(remove);
        NameInput.Text = original.Name;
        ServingInput.Text = original.Serving;
        SetAmount(Calories, original.Nutrition.Calories);
        SetAmount(Protein, original.Nutrition.Protein);
        SetAmount(Carbs, original.Nutrition.Carbs);
        SetAmount(Fat, original.Nutrition.Fat);
        SetAmount(Sodium, original.Nutrition.Details.Sodium);
        SetAmount(SaturatedFat, original.Nutrition.Details.SaturatedFat);
        SetAmount(Magnesium, original.Nutrition.Details.Magnesium);
        SetAmount(Zinc, original.Nutrition.Details.Zinc);
        SetAmount(Selenium, original.Nutrition.Details.Selenium);
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy)
            return;
        var name = NameInput.Text?.Trim();
        var serving = ServingInput.Text?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(serving))
        {
            ShowStatus("Enter the product name and serving size from the package.");
            return;
        }

        var current = original?.Nutrition ?? default;
        if (!TryAmount(Calories, current.Calories, out var calories) || calories is null)
        {
            ShowStatus("Enter calories of zero or more for one serving.");
            return;
        }
        if (!TryAmount(Protein, current.Protein, out var protein) || !TryAmount(Carbs, current.Carbs, out var carbs)
            || !TryAmount(Fat, current.Fat, out var fat) || !TryAmount(Sodium, current.Details.Sodium, out var sodium)
            || !TryAmount(SaturatedFat, current.Details.SaturatedFat, out var saturatedFat)
            || !TryAmount(Magnesium, current.Details.Magnesium, out var magnesium)
            || !TryAmount(Zinc, current.Details.Zinc, out var zinc)
            || !TryAmount(Selenium, current.Details.Selenium, out var selenium))
        {
            ShowStatus("Enter zero or more for each nutrient, or leave optional amounts blank.");
            return;
        }

        var updated = new SavedProduct(barcode, name, serving, new Nutrition(calories, protein, carbs, fat)
        {
            Details = current.Details with
            {
                Sodium = sodium, SaturatedFat = saturatedFat, Magnesium = magnesium, Zinc = zinc, Selenium = selenium
            }
        });

        busy = true;
        SaveButton.IsEnabled = false;
        try
        {
            if (!await Task.Run(() => diary.SaveProduct(updated, editing: original is not null)))
            {
                ShowStatus("This barcode’s saved label changed. Open the barcode again to reload it.");
                return;
            }
            await CloseAsync(updated);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The package label could not be saved. Try again.");
        }
        finally
        {
            SaveButton.IsEnabled = true;
            busy = false;
        }
    }

    private async void RemoveClicked(object? sender, EventArgs e)
    {
        if (busy || original is null)
            return;
        busy = true;
        try
        {
            if (!await DisplayAlertAsync("Remove saved product?", original.Name, "Remove", "Cancel"))
                return;
            await Task.Run(() => diary.DeleteProduct(barcode));
            await CloseAsync(null);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The saved product could not be removed. Try again.");
        }
        finally
        {
            busy = false;
        }
    }

    private async Task CloseAsync(SavedProduct? product)
    {
        if (IsTopPage)
        {
            await Navigation.PopAsync();
            onSaved(product);
        }
    }

    private static bool TryAmount(Entry input, double? original, out double? value) =>
        Nutrition.TryParseOptionalAmount(input.Text, original, out value);

    private static void SetAmount(Entry input, double? value) => input.Text = value?.ToString(CultureInfo.CurrentCulture);

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
