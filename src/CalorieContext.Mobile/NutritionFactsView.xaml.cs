namespace CalorieContext.Mobile;

public partial class NutritionFactsView : ContentView
{
    private readonly List<(NutritionFact Fact, Span Amount, Label Percent)> rows = [];

    public NutritionFactsView()
    {
        InitializeComponent();
        AddRows(MainRows, NutritionFact.Main);
        AddRows(VitaminRows, NutritionFact.VitaminsAndMinerals);
    }

    internal void ShowPortion(string? serving, Nutrition? portion, bool previouslyLogged = false)
    {
        ServingSize.Text = serving ?? "—";
        AmountHeading.Text = previouslyLogged ? "Amount previously logged" : "Amount for this portion";
        CaloriesAmount.Text = NutritionFact.FormatNumber(portion?.Calories);
        foreach (var (fact, amount, percent) in rows)
        {
            var (formattedAmount, formattedPercent) = fact.Format(portion);
            amount.Text = $" {formattedAmount}";
            percent.Text = formattedPercent;
        }
    }

    private void VitaminsClicked(object? sender, EventArgs e)
    {
        VitaminRows.IsVisible = !VitaminRows.IsVisible;
        VitaminsButton.Text = VitaminRows.IsVisible ? "Hide vitamins and minerals" : "Show vitamins and minerals";
    }

    private void AddRows(VerticalStackLayout section, IEnumerable<NutritionFact> facts)
    {
        var dailyValueStyle = (Style)Resources["DailyValueCell"];
        foreach (var fact in facts)
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#776F69"), Color.FromArgb("#91877F"));
            section.Children.Add(line);

            FontAttributes weight = fact.Emphasis ? FontAttributes.Bold : FontAttributes.None;
            var amount = new Span();
            var nutrient = new Label
            {
                FontSize = 14,
                FormattedText = new FormattedString { Spans = { new Span { Text = fact.Name, FontAttributes = weight }, amount } },
                Padding = new Thickness(12 + 10 * fact.Indent, 4, 8, 4),
                VerticalTextAlignment = TextAlignment.Center
            };
            var percent = new Label { Style = dailyValueStyle, FontSize = 14, FontAttributes = weight };
            var row = new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(new GridLength(60))]
            };
            row.Add(nutrient);
            row.Add(percent, 1, 0);
            section.Children.Add(row);
            rows.Add((fact, amount, percent));
        }
    }
}
