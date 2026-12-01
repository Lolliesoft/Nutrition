using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace NutritionDiary.Wpf;

internal enum NutritionFact
{
    TotalFat, SaturatedFat, TransFat, Cholesterol, Sodium, TotalCarbohydrate,
    DietaryFiber, TotalSugars, AddedSugars, Protein, VitaminD, Calcium, Iron, Potassium
}

internal sealed partial class NutritionFactsView : UserControl
{
    private sealed record Fact(NutritionFact Id, string Name, string Unit, Func<Nutrients, double?>? Amount = null,
        bool Bold = false, int Indent = 0, string? ItalicPrefix = null);

    private static readonly Fact[] MainFacts =
    [
        new(NutritionFact.TotalFat, "Total Fat", "g", n => n.Fat, Bold: true),
        new(NutritionFact.SaturatedFat, "Saturated Fat", "g", n => n.SatFat, Indent: 16),
        new(NutritionFact.TransFat, "Fat", "g", Indent: 16, ItalicPrefix: "Trans"),
        new(NutritionFact.Cholesterol, "Cholesterol", "mg", n => n.Cholesterol, Bold: true),
        new(NutritionFact.Sodium, "Sodium", "mg", n => n.Sodium, Bold: true),
        new(NutritionFact.TotalCarbohydrate, "Total Carbohydrate", "g", n => n.Carbs, Bold: true),
        new(NutritionFact.DietaryFiber, "Dietary Fiber", "g", n => n.Fiber, Indent: 16),
        new(NutritionFact.TotalSugars, "Total Sugars", "g", n => n.Sugar, Indent: 16),
        new(NutritionFact.AddedSugars, "Added Sugars", "g", Indent: 32),
        new(NutritionFact.Protein, "Protein", "g", n => n.Protein, Bold: true)
    ];
    private static readonly Fact[] VitaminsAndMinerals =
    [
        new(NutritionFact.VitaminD, "Vitamin D", "mcg"),
        new(NutritionFact.Calcium, "Calcium", "mg", n => n.Calcium),
        new(NutritionFact.Iron, "Iron", "mg"),
        new(NutritionFact.Potassium, "Potassium", "mg")
    ];
    private readonly List<(Fact Fact, Run Amount, TextBlock DailyValue)> rows = [];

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
        foreach (var (fact, amount, dailyValue) in rows)
        {
            var value = nutrition is null ? null : fact.Amount?.Invoke(nutrition);
            amount.Text = value.HasValue ? $"  {FormatAmount(value)} {fact.Unit}" : "  —";
            dailyValue.Text = dailyValues is not null && dailyValues.TryGetValue(fact.Id, out var percent)
                ? $"{percent:0.##}%"
                : "";
        }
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
            rows.Add((fact, amount, dailyValue));
        }
    }
}
