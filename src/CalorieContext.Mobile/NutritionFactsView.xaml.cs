namespace CalorieContext.Mobile;

public partial class NutritionFactsView : ContentView
{
    private readonly List<(NutritionFact Fact, Span Amount, Label Percent)> rows = [];
    private NutritionFactsLayout? displayedLayout;
    private Nutrition? currentPortion;

    public NutritionFactsView()
    {
        InitializeComponent();
    }

    internal void ShowPortion(string? serving, Nutrition? portion, bool previouslyLogged = false,
        CatalogSource? sourceWhenEmpty = null)
    {
        currentPortion = portion;
        var layout = NutritionFactsLayout.For(portion, sourceWhenEmpty);
        if (layout != displayedLayout)
        {
            displayedLayout = layout;
            rows.Clear();
            MainRows.Children.Clear();
            VitaminRows.Children.Clear();
            AddRows(MainRows, layout.Main);
            if (VitaminRows.IsVisible) AddRows(VitaminRows, layout.Additional);
            CanadianFooter.IsVisible = layout.Canadian;
            ReferenceNote.Text = layout.Canadian
                ? "Canadian Daily Values for this portion. Saturated and trans fats share one percentage. A dash means the amount is unavailable."
                : "* Percent Daily Values use U.S. FDA references for this portion. A dash means the amount is unavailable.";
        }
        ServingSize.Text = serving ?? "—";
        AmountHeading.Text = previouslyLogged ? "Amount previously logged" : "Amount for this portion";
        CaloriesAmount.Text = NutritionFact.FormatNumber(portion?.Calories);
        UpdateRows(0);
    }

    private void UpdateRows(int start)
    {
        for (var i = start; i < rows.Count; i++)
        {
            var (fact, amount, percent) = rows[i];
            var (formattedAmount, formattedPercent) = fact.Format(currentPortion);
            amount.Text = $" {formattedAmount}";
            percent.Text = formattedPercent;
        }
    }

    private void VitaminsClicked(object? sender, EventArgs e)
    {
        // Most portion edits never expand the secondary facts. Build their
        // native controls once on demand using the latest portion and layout.
        if (VitaminRows.Children.Count == 0 && displayedLayout != null)
        {
            int start = rows.Count;
            AddRows(VitaminRows, displayedLayout.Additional);
            UpdateRows(start);
        }
        VitaminRows.IsVisible = !VitaminRows.IsVisible;
        VitaminsButton.Text = VitaminRows.IsVisible ? "Hide vitamins and minerals" : "Show vitamins and minerals";
    }

    private void AddRows(VerticalStackLayout section, IEnumerable<NutritionFact> facts)
    {
        var dailyValueStyle = (Style)Resources["DailyValueCell"];
        // Keep the shaded column aligned even on rows without a reported percentage.
        var width = 60 * Math.Clamp(global::Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f, 1f, 1.7f);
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
                ColumnDefinitions = [new(GridLength.Star), new(new GridLength(width))]
            };
            row.Add(nutrient);
            row.Add(percent, 1, 0);
            section.Children.Add(row);
            rows.Add((fact, amount, percent));
        }
    }
}
