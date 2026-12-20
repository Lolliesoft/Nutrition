using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal enum NutritionFact
{
    TotalFat, SaturatedFat, TransFat, Cholesterol, Sodium, TotalCarbohydrate,
    DietaryFiber, TotalSugars, AddedSugars, Protein, VitaminD, Calcium, Iron, Potassium, Phosphorus, Magnesium, Zinc, Selenium, VitaminC, VitaminB12, TotalFolate, Copper, Manganese
}

internal sealed partial class NutritionFactsView : UserControl
{
    private sealed record Fact(NutritionFact Id, string Name, string Unit, Func<Nutrients, double?>? Amount = null,
        bool Bold = false, int Indent = 0, string? ItalicPrefix = null);

    private static readonly Fact[] MainFacts =
    [
        new(NutritionFact.TotalFat, "Total Fat", "g", n => n.Fat, Bold: true),
        new(NutritionFact.SaturatedFat, "Saturated Fat", "g", n => n.SatFat, Indent: 16),
        new(NutritionFact.TransFat, "Fat", "g", n => n.Additional.TransFat, Indent: 16, ItalicPrefix: "Trans"),
        new(NutritionFact.Cholesterol, "Cholesterol", "mg", n => n.Cholesterol, Bold: true),
        new(NutritionFact.Sodium, "Sodium", "mg", n => n.Sodium, Bold: true),
        new(NutritionFact.TotalCarbohydrate, "Total Carbohydrate", "g", n => n.Carbs, Bold: true),
        new(NutritionFact.DietaryFiber, "Dietary Fiber", "g", n => n.Fiber, Indent: 16),
        new(NutritionFact.TotalSugars, "Total Sugars", "g", n => n.Sugar, Indent: 16),
        new(NutritionFact.AddedSugars, "Added Sugars", "g", n => n.AddedSugars, Indent: 32),
        new(NutritionFact.Protein, "Protein", "g", n => n.Protein, Bold: true)
    ];
    private static readonly Fact[] VitaminsAndMinerals =
    [
        new(NutritionFact.VitaminD, "Vitamin D", "mcg", n => n.Additional.VitaminD),
        new(NutritionFact.Calcium, "Calcium", "mg", n => n.Calcium),
        new(NutritionFact.Iron, "Iron", "mg", n => n.Additional.Iron),
        new(NutritionFact.Potassium, "Potassium", "mg", n => n.Potassium),
        new(NutritionFact.Phosphorus, "Phosphorus", "mg", n => n.Phosphorus),
        new(NutritionFact.Magnesium, "Magnesium", "mg", n => n.Additional.Magnesium),
        new(NutritionFact.Zinc, "Zinc", "mg", n => n.Additional.Zinc),
        new(NutritionFact.Selenium, "Selenium", "mcg", n => n.Additional.Selenium),
        new(NutritionFact.VitaminC, "Vitamin C", "mg", n => n.Additional.VitaminC),
        new(NutritionFact.VitaminB12, "Vitamin B12", "mcg", n => n.Additional.VitaminB12),
        new(NutritionFact.TotalFolate, "Total folate", "mcg", n => n.Additional.TotalFolate),
        new(NutritionFact.Copper, "Copper", "mg", n => n.Additional.Copper),
        new(NutritionFact.Manganese, "Manganese", "mg", n => n.Additional.Manganese)
    ];
    private readonly List<(Fact Fact, Run Amount, TextBlock DailyValue, Border Row, Run Name)> rows = [];

    internal NutritionFactsView()
    {
        InitializeComponent();
        AddRows(MainRows, MainFacts);
        AddRows(VitaminAndMineralRows, VitaminsAndMinerals);
    }

    internal static string FormatAmount(double? value) =>
        value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";

    // Percentages belong to the displayed portion and are supplied by its source.
    internal void SetNutrition(string? serving, Nutrients? nutrition, double? quantity = 1,
        IReadOnlyDictionary<NutritionFact, double>? dailyValues = null)
    {
        ServingSize.Text = string.IsNullOrWhiteSpace(serving) ? "—" : serving;
        AmountHeading.Text = quantity switch
        {
            1 => "Amount per serving",
            null => "Amount for entered quantity",
            _ => $"Amount for {quantity:G} servings"
        };
        CaloriesAmount.Text = FormatAmount(nutrition?.Calories);
        var carbohydrateSource = nutrition?.Sources?.AvailableCarbohydrate;
        foreach (var (fact, amount, dailyValue, row, name) in rows)
        {
            var value = nutrition is null ? null : fact.Amount?.Invoke(nutrition);
            amount.Text = value.HasValue ? $"  {FormatAmount(value)} {fact.Unit}" : "  —";
            bool availableCarbohydrate = fact.Id == NutritionFact.TotalCarbohydrate && carbohydrateSource is not null;
            if (fact.Id == NutritionFact.TotalCarbohydrate)
                name.Text = availableCarbohydrate ? "Available Carbohydrate" : fact.Name;
            if (fact.Id == NutritionFact.DietaryFiber && name.Parent is TextBlock text)
                text.Margin = new Thickness(carbohydrateSource is null ? 10 + fact.Indent : 10, 2, 6, 2);
            dailyValue.Text = !availableCarbohydrate && dailyValues is not null && dailyValues.TryGetValue(fact.Id, out var percent)
                ? $"{percent:0.##}%"
                : "";
            if (fact.Id is NutritionFact.Phosphorus or NutritionFact.Magnesium or NutritionFact.Zinc or NutritionFact.Selenium
                or NutritionFact.VitaminC or NutritionFact.VitaminB12 or NutritionFact.TotalFolate or NutritionFact.Copper or NutritionFact.Manganese)
                row.Visibility = value.HasValue ? Visibility.Visible : Visibility.Collapsed;
        }
        NutrientSourceRows.Children.Clear();
        if (nutrition?.Additional.Corrections is > 0)
            NutrientSourceRows.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap,
                Text = "User corrected · " + NutritionField.CorrectedNames(nutrition.Additional.Corrections) });
        if (carbohydrateSource is not null)
            AddSource("Available carbohydrate (with sugar alcohols)", nutrition?.Carbs, carbohydrateSource);
        AddSource("Added sugars", nutrition?.AddedSugars, nutrition?.Sources?.AddedSugars);
        AddSource("Potassium", nutrition?.Potassium, nutrition?.Sources?.Potassium);
        AddSource("Phosphorus", nutrition?.Phosphorus, nutrition?.Sources?.Phosphorus);
        NutrientSourcePanel.Visibility = NutrientSourceRows.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddSource(string nutrient, double? amount, NutrientSource? source)
    {
        if (amount is null) return;
        string label = $"{nutrient} · {source?.Title ?? "Source unavailable"}";
        NutrientSourceRows.Children.Add(source?.AsReference() is HealthReference reference
            ? HealthGuidanceView.ReferenceLink(reference with { Title = label })
            : new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 7) });
    }

    private void AddRows(Panel section, IEnumerable<Fact> facts)
    {
        foreach (var fact in facts)
        {
            var amount = new Run();
            var text = new TextBlock { Margin = new Thickness(10 + fact.Indent, 2, 6, 2), TextWrapping = TextWrapping.Wrap };
            var name = new Run(fact.Name) { FontWeight = fact.Bold ? FontWeights.Bold : FontWeights.Normal };
            if (fact.ItalicPrefix is string prefix)
            {
                text.Inlines.Add(new Run(prefix) { FontStyle = FontStyles.Italic, FontWeight = name.FontWeight });
                name.Text = " " + fact.Name;
            }
            text.Inlines.Add(name);
            text.Inlines.Add(amount);

            var dailyValue = new TextBlock
            {
                Margin = new Thickness(4, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right, FontWeight = fact.Bold ? FontWeights.Bold : FontWeights.Normal
            };
            var column = new Border { Child = dailyValue };
            column.SetResourceReference(Border.BackgroundProperty, "NutritionFactsDailyValue");

            var contents = new Grid();
            contents.ColumnDefinitions.Add(new ColumnDefinition());
            contents.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = GridLength.Auto, MinWidth = 60, SharedSizeGroup = "DailyValue"
            });
            Grid.SetColumn(column, 1);
            contents.Children.Add(text);
            contents.Children.Add(column);
            var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = contents };
            row.SetResourceReference(Border.BorderBrushProperty, "NutritionFactsRule");
            section.Children.Add(row);
            rows.Add((fact, amount, dailyValue, row, name));
        }
    }
}
