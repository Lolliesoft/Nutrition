using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class ProductLabelPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly SavedProduct? original;
    private readonly string barcode;
    private readonly Func<SavedProduct, Task>? afterSave;
    private bool busy;

    internal ProductLabelPage(DiaryStore diary, string barcode, SavedProduct? original, Func<SavedProduct, Task>? afterSave = null)
    {
        this.diary = diary;
        this.original = original;
        this.barcode = barcode;
        this.afterSave = afterSave;
        InitializeComponent();

        Barcode.Text = $"GTIN {barcode}";
        if (afterSave is not null)
            SaveButton.Text = "Save and choose amount";
        ExtraNutrition.Load(original?.Nutrition ?? default, "Product",
            nameof(NutritionDetails.Sodium), nameof(NutritionDetails.SaturatedFat));
        ServingMeasurementsFields.Load(original?.Nutrition.Details.ServingMeasurements, "Product");
        ExtraNutrition.AttachKeyboard(this, LabelScroll, NameInput, ServingInput, ServingMeasurementsFields,
            Calories, Protein, Carbs, Fat, Sodium, SaturatedFat);
        LabelScan.Connect(this, ServingInput, ServingMeasurementsFields, ExtraNutrition, () => busy,
            (nameof(Nutrition.Calories), Calories), (nameof(Nutrition.Protein), Protein),
            (nameof(Nutrition.Carbs), Carbs), (nameof(Nutrition.Fat), Fat),
            (nameof(NutritionDetails.Sodium), Sodium), (nameof(NutritionDetails.SaturatedFat), SaturatedFat));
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
        IngredientsInput.Text = original.Nutrition.Details.Ingredients;
    }

    private bool IsTopPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (busy || LabelScan.IsReading || !await PremiumAccess.RequireAsync(this, PremiumFeature.Barcode))
            return;
        var name = NameInput.Text?.Trim();
        var serving = ServingInput.Text?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(serving))
        {
            if (string.IsNullOrEmpty(name)) ShowStatus("Enter the product name.", NameInput);
            else ShowStatus("Enter the serving size from the package.", ServingInput);
            return;
        }
        if (IngredientsInput.Text?.Trim().Length > NutritionDetails.IngredientTextLimit)
        {
            ShowStatus("Package ingredients and statements must fit in 4,000 characters.", IngredientsInput);
            return;
        }
        if (!ServingMeasurementsFields.TryRead(out var measurements, out var servingError))
        {
            ShowStatus(servingError!, ServingMeasurementsFields.InvalidField);
            return;
        }

        var current = original?.Nutrition ?? default;
        if (!TryAmount(Calories, current.Calories, out var calories) || calories is null)
        {
            ShowStatus("Enter calories of zero or more for one serving.", Calories);
            return;
        }
        bool ReadOptional(Entry field, string label, double? previous, out double? amount)
        {
            if (TryAmount(field, previous, out amount)) return true;
            ShowStatus($"Enter zero or more for {label}, or leave it blank.", field);
            return false;
        }
        if (!ReadOptional(Protein, "protein", current.Protein, out var protein)
            || !ReadOptional(Carbs, "carbs", current.Carbs, out var carbs)
            || !ReadOptional(Fat, "fat", current.Fat, out var fat)
            || !ReadOptional(Sodium, "sodium", current.Details.Sodium, out var sodium)
            || !ReadOptional(SaturatedFat, "saturated fat", current.Details.SaturatedFat, out var saturatedFat)) return;
        var details = ExtraNutrition.ReadDetails(out var nutrientError);
        if (nutrientError is not null)
        {
            ExtraNutrition.Expand();
            ShowStatus(nutrientError, ExtraNutrition.InvalidField);
            return;
        }

        var updated = new SavedProduct(barcode, name, serving, new Nutrition(calories, protein, carbs, fat)
        {
            Details = details with
            {
                Sodium = sodium,
                SaturatedFat = saturatedFat,
                ServingMeasurements = measurements,
                Ingredients = NutritionDetails.NormalizeIngredients(IngredientsInput.Text)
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
            if (!IsTopPage)
                return;
            await CloseAsync();
            if (afterSave is not null)
                await afterSave(updated);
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
        if (busy || LabelScan.IsReading || original is null)
            return;
        busy = true;
        try
        {
            if (!await DisplayAlertAsync("Remove saved product?", original.Name, "Remove", "Cancel"))
                return;
            if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Barcode)) return;
            await Task.Run(() => diary.DeleteProduct(barcode));
            await CloseAsync();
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

    private async Task CloseAsync()
    {
        if (IsTopPage)
            await Navigation.PopAsync();
    }

    private static bool TryAmount(Entry input, double? original, out double? value) =>
        Nutrition.TryParseOptionalAmount(input.Text, original, out value);

    private static void SetAmount(Entry input, double? value) => input.Text = value?.ToString(CultureInfo.CurrentCulture);

    private void ShowStatus(string text, InputView? field = null)
    {
        Status.Text = text;
        Status.IsVisible = true;
        if (field != null) Dispatcher.Dispatch(() => field.Focus());
        SemanticScreenReader.Default.Announce(text);
    }
}
