using System.Globalization;

namespace CalorieContext.Mobile;

public partial class RecipeIngredientPage : ContentPage
{
    private readonly RecipeIngredient original;
    private readonly Action<RecipeIngredient?> select;
    private readonly Page? pickerPage;
    private PortionUnit unit;
    private double? generatedAmount;
    private bool closing;

    internal RecipeIngredientPage(RecipeIngredient original, Action<RecipeIngredient?> select, bool editing = false, Page? pickerPage = null,
        ImportedLine? importedLine = null, CatalogFood? catalogFood = null, bool scanPicker = false)
    {
        this.original = original;
        this.select = select;
        this.pickerPage = pickerPage;
        InitializeComponent();
        FoodName.Text = original.Name;
        LabelServing.Text = original.Serving;
        LabelServing.IsVisible = original.Serving is not null;
        PortionOptions.Configure(original.Measurements.Weight.HasValue, original.Measurements.PackageCount.HasValue,
            "RecipeIngredient", "RecipeIngredientWholePackage");
        PortionOptions.UnitSelected += UnitSelected;
        PortionOptions.WholePackageSelected += WholePackageSelected;
        if (importedLine is null)
            SelectPortion(original.Unit, original.Amount);
        else
        {
            var grams = original.UsesGrams || original.Measurements.Weight.HasValue ? importedLine.Grams(catalogFood) : null;
            OriginalLine.Text = $"Recipe calls for {importedLine.Original}\n" + (grams is null
                ? "Enter the amount for the whole batch. No matching measure was found."
                : "Confirm the weight for the whole batch.");
            OriginalLine.IsVisible = true;
            SelectPortion(grams is null ? original.Unit : PortionUnit.Grams, grams);
        }
        Amount.TextChanged += (_, _) => ShowPortion();
        RemoveButton.IsVisible = editing;
        if (editing)
        {
            Title = "Edit ingredient";
            SaveButton.Text = "Save ingredient";
        }
        if (scanPicker)
        {
            Title = editing ? "Edit portion" : "Food portion";
            SaveButton.Text = editing ? "Save portion" : "Add to meal";
            RemoveButton.Text = "Remove";
        }
    }

    private void UnitSelected(PortionUnit selected)
    {
        if (selected == unit)
            return;
        var converted = ReadAmount() is double amount ? original.Measurements.Convert(amount, unit, selected) : null;
        SelectPortion(selected, converted);
    }

    private void WholePackageSelected(object? sender, EventArgs e)
    {
        if (original.Measurements.PackageCount is double count)
            SelectPortion(PortionUnit.Servings, count);
    }

    private void SelectPortion(PortionUnit selected, double? amount)
    {
        unit = selected;
        PortionOptions.ShowUnit(unit);
        bool grams = unit == PortionUnit.Grams;
        AmountLabel.Text = grams ? "Amount (g)" : "Servings";
        SemanticProperties.SetDescription(Amount, grams ? "Amount in grams" : "Number of servings");
        generatedAmount = amount;
        string? text = amount?.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, text?.Length ?? 0);
        Amount.Text = text;
        ShowPortion();
    }

    private double? ReadAmount() =>
        ServingMeasurements.TryReadAmount(Amount.Text, generatedAmount, out var amount) ? amount : null;

    private RecipeIngredient? ReadPortion() => ReadAmount() is double amount ? original.ForPortion(amount, unit) : null;

    private void ShowPortion()
    {
        var portion = ReadPortion();
        SaveButton.IsEnabled = portion is not null;
        Facts.ShowPortion(portion?.Portion, portion?.Nutrition, sourceWhenEmpty: original.Nutrition.Details.CatalogSource);
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (ReadPortion() is { } portion)
            await ReturnAsync(portion);
    }

    private async void RemoveClicked(object? sender, EventArgs e) => await ReturnAsync(null);

    private async Task ReturnAsync(RecipeIngredient? ingredient)
    {
        var stack = Navigation.NavigationStack.ToArray();
        if (closing || !ReferenceEquals(stack.LastOrDefault(), this))
            return;
        int pickerIndex = Array.IndexOf(stack, pickerPage);
        if (pickerPage is not null && pickerIndex < 1)
            return;

        closing = true;
        try { select(ingredient); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
        {
            await DisplayAlertAsync("Couldn’t update the list", "Reopen the list and try again.", "OK");
            closing = false;
            return;
        }
        if (pickerIndex > 0)
            for (int index = stack.Length - 2; index >= pickerIndex; index--)
                Navigation.RemovePage(stack[index]);
        await Navigation.PopAsync();
    }
}
