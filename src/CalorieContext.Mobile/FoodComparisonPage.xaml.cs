using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class FoodComparisonPage : ContentPage
{
    private const string StandardServing = "100 g";
    private readonly DiaryStore diary;
    private readonly DateOnly day;
    private readonly string? meal;
    private readonly EntryDestination destination;
    private readonly CatalogFood[] foods;
    private readonly CatalogPortion?[] servings = new CatalogPortion?[2];
    private bool working;
    private bool nutrientsLoaded;

    internal FoodComparisonPage(DiaryStore diary, DateOnly day, string? meal, EntryDestination destination,
        CatalogFood left, CatalogFood right)
    {
        this.diary = diary;
        this.day = day;
        this.meal = meal;
        this.destination = destination;
        foods = [left, right];
        InitializeComponent();
        LeftName.Text = left.Name;
        RightName.Text = right.Name;
        LeftSource.Text = left.Source.Label();
        RightSource.Text = right.Source.Label();
        LeftServing.Text = RightServing.Text = StandardServing;
        LeftServingButton.IsVisible = left.Portions.Count > 0;
        RightServingButton.IsVisible = right.Portions.Count > 0;
        SemanticProperties.SetDescription(LeftServingButton, $"Choose a serving for {left.Name}, {LeftSource.Text}");
        SemanticProperties.SetDescription(RightServingButton, $"Choose a serving for {right.Name}, {RightSource.Text}");
        string action = destination == EntryDestination.Draft ? "Plan" : "Log";
        LeftLogButton.Text = $"{action} left food";
        RightLogButton.Text = $"{action} right food";
        SemanticProperties.SetDescription(LeftLogButton, $"{action} {left.Name}, {LeftSource.Text}");
        SemanticProperties.SetDescription(RightLogButton, $"{action} {right.Name}, {RightSource.Text}");

        AddNutrient(MacroRows, "Calories", Nutrition.FormatCalories(left.Per100Grams.Calories),
            Nutrition.FormatCalories(right.Per100Grams.Calories));
        foreach (var nutrient in DiaryNutrient.Macros)
            AddNutrient(MacroRows, nutrient);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (nutrientsLoaded)
            return;
        nutrientsLoaded = true;

        IReadOnlyList<DiaryNutrient> tracked;
        try { tracked = await Task.Run(diary.ReadDiaryNutrients); }
        catch (Exception error) when (error is SqliteException or InvalidDataException) { tracked = []; }

        foreach (var nutrient in tracked)
            AddNutrient(TrackedRows, nutrient);
        TrackedSection.IsVisible = tracked.Count > 0;
        foreach (var nutrient in DiaryNutrient.Optional.Except(tracked))
            AddNutrient(OtherRows, nutrient);
        MoreNutrientsButton.IsEnabled = true;
    }

    private void AddNutrient(VerticalStackLayout rows, DiaryNutrient nutrient) => AddNutrient(rows, nutrient.Name,
        Format(nutrient.Read(foods[0].Per100Grams), nutrient.Unit), Format(nutrient.Read(foods[1].Per100Grams), nutrient.Unit));

    private static string Format(double? value, string unit) => value is double amount ? DiaryTargets.Format(amount, unit) : "—";

    private void AddNutrient(VerticalStackLayout rows, string name, string left, string right)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)],
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 8, RowSpacing = 1, Padding = new Thickness(0, 5)
        };
        var title = new Label { Text = name, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
        title.SetDynamicResource(StyleProperty, "Caption");
        row.Add(title);
        Grid.SetColumnSpan(title, 2);
        row.Add(AmountLabel(foods[0], name, left), 0, 1);
        row.Add(AmountLabel(foods[1], name, right), 1, 1);
        var divider = new BoxView { HeightRequest = 1, InputTransparent = true };
        divider.SetDynamicResource(BoxView.ColorProperty, "Divider");
        rows.Add(divider);
        rows.Add(row);
    }

    private static Label AmountLabel(CatalogFood food, string nutrient, string value)
    {
        var label = new Label { Text = value, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
        string amount = value == "—" ? "unavailable" : value;
        SemanticProperties.SetDescription(label, $"{food.Source.Label()}, {food.Name}, {nutrient} per 100 grams, {amount}");
        return label;
    }

    private void MoreNutrientsClicked(object? sender, EventArgs e)
    {
        OtherRows.IsVisible = !OtherRows.IsVisible;
        MoreNutrientsButton.Text = OtherRows.IsVisible ? "Hide extra nutrients" : "Show more nutrients";
    }

    private async void ServingClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        int side = ReferenceEquals(sender, LeftServingButton) ? 0 : 1;
        var portions = foods[side].Portions;
        string[] options = [StandardServing, .. portions.Select(portion => portion.Label)];
        working = true;
        try
        {
            string? choice = await DisplayActionSheetAsync("Portion to log", "Cancel", null, options);
            int index = Array.IndexOf(options, choice);
            if (index < 0)
                return;
            servings[side] = index == 0 ? null : portions[index - 1];
            var label = side == 0 ? LeftServing : RightServing;
            label.Text = options[index];
        }
        finally { working = false; }
    }

    private async void LogClicked(object? sender, EventArgs e)
    {
        if (working)
            return;
        int side = ReferenceEquals(sender, LeftLogButton) ? 0 : 1;
        working = true;
        try
        {
            await Navigation.PushAsync(new EntryPage(diary, day, food: foods[side], meal: meal, destination: destination,
                initialCatalogGrams: servings[side]?.Grams));
        }
        finally { working = false; }
    }
}
