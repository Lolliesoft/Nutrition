using System.Globalization;

namespace CalorieContext.Mobile;

public partial class RecipeIngredientPage : ContentPage
{
    private readonly RecipeIngredient original;
    private readonly Action<RecipeIngredient?> select;
    private readonly Page? pickerPage;
    private bool closing;

    internal RecipeIngredientPage(RecipeIngredient original, Action<RecipeIngredient?> select, bool editing = false, Page? pickerPage = null)
    {
        this.original = original;
        this.select = select;
        this.pickerPage = pickerPage;
        InitializeComponent();
        FoodName.Text = original.Name;
        LabelServing.Text = original.Serving;
        LabelServing.IsVisible = original.Serving is not null;
        AmountLabel.Text = original.UsesGrams ? "Amount (g)" : "Servings";
        SemanticProperties.SetDescription(Amount, original.UsesGrams ? "Amount in grams" : "Number of servings");
        string amount = original.Amount.ToString(CultureInfo.CurrentCulture);
        Amount.MaxLength = Math.Max(Amount.MaxLength, amount.Length);
        Amount.TextChanged += AmountChanged;
        Amount.Text = amount;
        RemoveButton.IsVisible = editing;
        if (editing)
        {
            Title = "Edit ingredient";
            SaveButton.Text = "Save ingredient";
        }
    }

    private void AmountChanged(object? sender, TextChangedEventArgs e)
    {
        bool valid = TryReadAmount(out double quantity);
        SaveButton.IsEnabled = valid;
        Facts.ShowPortion(valid ? original.Describe(quantity) : null, valid ? original.Resize(quantity).Nutrition : null);
    }

    private bool TryReadAmount(out double quantity)
    {
        bool valid = Nutrition.TryParseOptionalAmount(Amount.Text, original.Amount, out var parsed);
        quantity = parsed.GetValueOrDefault();
        return valid && quantity > 0;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (TryReadAmount(out double quantity))
            await ReturnAsync(original.Resize(quantity));
    }

    private async void RemoveClicked(object? sender, EventArgs e) => await ReturnAsync(null);

    private async Task ReturnAsync(RecipeIngredient? ingredient)
    {
        if (closing)
            return;
        closing = true;
        select(ingredient);
        if (pickerPage is not null)
            Navigation.RemovePage(pickerPage);
        await Navigation.PopAsync();
    }
}
