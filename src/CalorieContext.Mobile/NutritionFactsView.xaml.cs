namespace CalorieContext.Mobile;

public partial class NutritionFactsView : ContentView
{
    private readonly List<(NutritionFact Fact, Label Amount, Label Percent)> rows = [];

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
            (amount.Text, percent.Text) = fact.Format(portion);
        }
    }

    private void VitaminsClicked(object? sender, EventArgs e)
    {
        VitaminRows.IsVisible = !VitaminRows.IsVisible;
        VitaminsButton.Text = VitaminRows.IsVisible ? "Hide vitamins and minerals" : "Show vitamins and minerals";
    }

    private void AddRows(VerticalStackLayout section, IEnumerable<NutritionFact> facts)
    {
        foreach (var fact in facts)
        {
            var line = new BoxView { HeightRequest = 1 };
            line.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#D9CAD7"), Color.FromArgb("#59485C"));
            section.Children.Add(line);

            FontAttributes weight = fact.Emphasis ? FontAttributes.Bold : FontAttributes.None;
            var name = new Label { Text = fact.Name, FontSize = 14, FontAttributes = weight,
                Margin = new Thickness(10 * fact.Indent, 0, 0, 0), VerticalOptions = LayoutOptions.Center };
            var amount = new Label { FontSize = 14, HorizontalTextAlignment = TextAlignment.End,
                VerticalOptions = LayoutOptions.Center };
            var percent = new Label { FontSize = 14, FontAttributes = weight, HorizontalTextAlignment = TextAlignment.End,
                VerticalOptions = LayoutOptions.Center };
            var row = new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(new GridLength(46))],
                ColumnSpacing = 6,
                Padding = new Thickness(12, 4)
            };
            row.Add(name);
            row.Add(amount, 1, 0);
            row.Add(percent, 2, 0);
            section.Children.Add(row);
            rows.Add((fact, amount, percent));
        }
    }
}
