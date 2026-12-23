using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodComparisonPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly FoodChoice[] foods;
    private readonly double[] portions = [1, 1];
    private readonly string? unit;
    private readonly List<(Label Left, Label Right, DiaryNutrient Nutrient)> rows = [];
    private bool working;
    private bool nutrientsLoaded;
    private bool common;
    private GoalImpactPanel? impact;

    internal FoodComparisonPage(DiaryStore diary, DateOnly day, string? meal, EntryDestination destination,
        FoodChoice left, FoodChoice right)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        foods = [left, right];
        unit = left.CommonUnit(right);
        InitializeComponent();
        LeftName.Text = left.Name;
        RightName.Text = right.Name;
        LeftSource.Text = left.Source;
        RightSource.Text = right.Source;
        LeftServing.Text = left.Serving;
        RightServing.Text = right.Serving;
        SemanticProperties.SetDescription(LeftServingButton, $"Choose a serving for {left.Name}, {left.Source}");
        SemanticProperties.SetDescription(RightServingButton, $"Choose a serving for {right.Name}, {right.Source}");
        string action = destination == EntryDestination.Draft ? "Plan" : "Log";
        LeftLogButton.Text = $"{action} left food";
        RightLogButton.Text = $"{action} right food";
        SemanticProperties.SetDescription(LeftLogButton, $"{action} {left.Name}, {left.Source}");
        SemanticProperties.SetDescription(RightLogButton, $"{action} {right.Name}, {right.Source}");
        BasisSelector.IsVisible = unit != null;
        ByAmount.Text = $"Per 100 {unit}";
        ShowIngredients.IsVisible = left.Product != null || right.Product != null;
        LeftIngredientHeading.Text = "Left · " + left.Name;
        RightIngredientHeading.Text = "Right · " + right.Name;
        LeftIngredients.Text = left.Basis.Details.Ingredients ?? "Ingredient list unavailable";
        RightIngredients.Text = right.Basis.Details.Ingredients ?? "Ingredient list unavailable";

        AddNutrient(MacroRows, new(0, "Calories", "kcal", n => n.Calories));
        foreach (var nutrient in DiaryNutrient.Macros) AddNutrient(MacroRows, nutrient);
        RefreshAmounts();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (nutrientsLoaded) return;
        nutrientsLoaded = true;
        IReadOnlyList<DiaryNutrient> tracked;
        try
        {
            var snapshot = await Task.Run(() => (Selected: diary.ReadDiaryNutrients(),
                Goals: GoalBaseline.For(diary.ReadDisplayGoals(), diary.ReadEntryContext(day, destination))));
            tracked = snapshot.Selected;
            impact = new GoalImpactPanel(DailyImpacts, snapshot.Goals, destination == EntryDestination.Draft, true);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException) { tracked = []; }
        foreach (var nutrient in tracked) AddNutrient(TrackedRows, nutrient);
        TrackedSection.IsVisible = tracked.Count > 0;
        foreach (var nutrient in DiaryNutrient.Optional.Except(tracked)) AddNutrient(OtherRows, nutrient);
        MoreNutrientsButton.IsEnabled = true;
        RefreshAmounts();
    }

    private void AddNutrient(VerticalStackLayout panel, DiaryNutrient nutrient)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Star)],
            ColumnSpacing = 6, Padding = new Thickness(0, 8)
        };
        var title = new Label { Text = nutrient.ShortName ?? nutrient.Name, FontSize = 13, VerticalOptions = LayoutOptions.Center };
        title.SetDynamicResource(StyleProperty, "Caption");
        var left = new Label { FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
        var right = new Label { FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
        row.Add(left);
        row.Add(title, 1);
        row.Add(right, 2);
        var divider = new BoxView { HeightRequest = 1, InputTransparent = true };
        divider.SetDynamicResource(BoxView.ColorProperty, "Divider");
        panel.Add(divider);
        panel.Add(row);
        rows.Add((left, right, nutrient));
    }

    private void RefreshAmounts()
    {
        Nutrition Amount(int side) => common ? foods[side].PerHundred() : foods[side].Basis.Scale(portions[side]);
        Nutrition left = Amount(0), right = Amount(1);
        impact?.Update(left, right, common ? $"100 {unit}" : "portion");
        NutritionHeading.Text = common ? $"Nutrition per 100 {unit}" : "Nutrition per portion";
        ServingHint.Text = unit == null ? "These portions have different or unknown measurements. Check both serving sizes."
            : common ? "Logging uses the selected portions above." : "Change either serving to recalculate.";
        foreach (var button in new[] { ByPortion, ByAmount })
        {
            bool selected = (button == ByAmount) == common;
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (selected ? ", selected" : ""));
        }
        foreach (var (first, second, nutrient) in rows)
        {
            SetValue(first, nutrient.Read(left), 0);
            SetValue(second, nutrient.Read(right), 1);
            void SetValue(Label label, double? value, int side)
            {
                label.Text = value is double n ? DiaryTargets.Format(n, nutrient.Unit) : "—";
                SemanticProperties.SetDescription(label,
                    $"{foods[side].Name}, {nutrient.Name}, {(value == null ? "unavailable" : label.Text)}");
            }
        }
    }

    private void BasisClicked(object? sender, EventArgs e)
    {
        common = sender == ByAmount && unit != null;
        RefreshAmounts();
    }

    private void IngredientsClicked(object? sender, EventArgs e)
    {
        IngredientPanel.IsVisible = !IngredientPanel.IsVisible;
        ShowIngredients.Text = IngredientPanel.IsVisible ? "Hide ingredients" : "Compare ingredients";
    }

    private void MoreNutrientsClicked(object? sender, EventArgs e)
    {
        OtherRows.IsVisible = !OtherRows.IsVisible;
        MoreNutrientsButton.Text = OtherRows.IsVisible ? "Hide extra nutrients" : "Show more nutrients";
    }

    private async void ServingClicked(object? sender, EventArgs e)
    {
        if (working) return;
        int side = ReferenceEquals(sender, LeftServingButton) ? 0 : 1;
        var food = foods[side];
        working = true;
        try
        {
            string description;
            double count;
            if (food.Catalog is { } catalog)
            {
                string[] options = ["100 g", .. catalog.Portions.Select(p => p.Label), "Enter grams"];
                string? choice = await DisplayActionSheetAsync("Choose portion", "Cancel", null, options);
                int index = Array.IndexOf(options, choice);
                if (index < 0) return;
                if (index < options.Length - 1)
                {
                    count = index == 0 ? 1 : catalog.Portions[index - 1].Grams / 100;
                    description = options[index];
                }
                else
                {
                    if (await RequestAmountAsync("Grams", portions[side] * 100) is not double grams) return;
                    count = grams / 100;
                    description = $"{grams:G} g";
                }
            }
            else
            {
                if (await RequestAmountAsync($"Servings · {food.Serving}", portions[side]) is not double servings) return;
                count = servings;
                description = DiaryEntry.DescribeServing(food.Serving, count)!;
            }
            portions[side] = count;
            (side == 0 ? LeftServing : RightServing).Text = description;
            common = false;
            RefreshAmounts();
        }
        finally { working = false; }
    }

    private async Task<double?> RequestAmountAsync(string title, double current)
    {
        string? text = await DisplayPromptAsync(title, "Enter a positive amount.", "Apply", "Cancel",
            maxLength: 12, keyboard: Keyboard.Numeric, initialValue: current.ToString("0.######"));
        if (text == null) return null;
        if (Nutrition.TryParseAmount(text, out double number) && number > 0) return number;
        await DisplayAlertAsync("Check amount", "Enter a number greater than zero.", "OK");
        return null;
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (working) return;
        int side = ReferenceEquals(sender, LeftLogButton) ? 0 : 1;
        working = true;
        try
        {
            var choice = foods[side];
            await Navigation.PushAsync(new EntryPage(diary, day, food: choice.Catalog, product: choice.Product,
                custom: choice.Custom, meal: meal, destination: destination,
                initialCatalogGrams: portions[side] * 100, initialLabelServings: portions[side]));
        }
        finally { working = false; }
    }
}
