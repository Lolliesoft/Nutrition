namespace CalorieContext.Mobile;

public partial class PortionAdjustmentPage : ContentPage
{
    private readonly PortionAdjustment editor;
    private readonly DiaryNutrient[] fields;
    private readonly Action<WeekSuggestion> accept;
    private readonly double?[] amounts;
    private readonly List<Action> resets = [];
    private PortionResult? result;
    private bool syncing;

    internal PortionAdjustmentPage(PortionAdjustment editor, DiaryNutrient[] fields,
        WeekSuggestion? current, Action<WeekSuggestion> accept)
    {
        this.editor = editor;
        this.fields = fields;
        this.accept = accept;
        amounts = current?.Choice.Foods.Select(PortionAdjustment.Amount).ToArray() ?? editor.Amounts;
        InitializeComponent();
        Meal.Text = editor.Original.Heading;
        for (int i = 0; i < amounts.Length; i++) AddFood(i, editor.Original.Foods[i]);
        var inputs = Foods.GetVisualTreeDescendants().OfType<Entry>().ToArray();
        ProfileKeyboard.SetOrder(inputs);
        if (inputs.Length > 0) inputs[^1].Completed += (_, _) => inputs[^1].Unfocus();
        ProfileKeyboard.Attach(this, EditorScroll);
        var footer = new FooterInsets(EditorLayout, SystemBarGap);
        Appearing += (_, _) => footer.Start();
        Disappearing += (_, _) => footer.Stop();
        RefreshPreview();
    }

    private void AddFood(int index, DiaryEntry food)
    {
        var title = new Label { Text = food.Name, FontSize = 16, FontAttributes = FontAttributes.Bold };
        var original = new Label { FontSize = 13, Text = food.PortionDescription is string portion
            ? $"Planned · {portion} · {food.Energy}" : $"No portion size · {food.Energy} · unchanged" };
        var labels = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        labels.Add(title);
        labels.Add(original);
        if (PortionAdjustment.Amount(food) is not double basis || basis <= 0)
        {
            Foods.Add(labels);
            return;
        }

        var line = new Grid
        {
            ColumnSpacing = 6, ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = 78 },
                new ColumnDefinition { Width = GridLength.Auto }
            }
        };
        var unit = PortionAdjustment.Unit(food);
        var amount = new Entry
        {
            Keyboard = Keyboard.Numeric, HorizontalTextAlignment = TextAlignment.End,
            FontSize = 17, MaxLength = 14, Text = NutritionFact.FormatNumber(amounts[index]),
            AutomationId = $"PortionAmount{index}"
        };
        SemanticProperties.SetDescription(amount, $"{food.Name} in {unit}");
        line.Add(labels, 0, 0);
        line.Add(amount, 1, 0);
        line.Add(new Label { Text = unit, FontSize = 13, VerticalOptions = LayoutOptions.Center }, 2, 0);

        double step = food.Grams.HasValue ? (basis >= 2 ? 1 : .01) : (basis >= .5 ? .25 : .01);
        var slider = new Slider
        {
            Maximum = Math.Max(step * 2, basis * 2), Minimum = Math.Min(step, basis),
            Value = amounts[index] ?? basis, MinimumHeightRequest = 44,
            AutomationId = $"PortionSlider{index}"
        };
        SemanticProperties.SetDescription(slider, $"Adjust {food.Name} in {unit}");
        slider.SetDynamicResource(Slider.MinimumTrackColorProperty, "Accent");
        slider.SetDynamicResource(Slider.MaximumTrackColorProperty, "ProgressTrack");
        slider.SetDynamicResource(Slider.ThumbColorProperty, "Accent");
        var group = new VerticalStackLayout { Spacing = 0 };
        group.Add(line);
        group.Add(slider);
        Foods.Add(group);

        slider.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            double value = Math.Round(Math.Max(step, Math.Round(e.NewValue / step) * step), 2);
            if (amounts[index] == value) return;
            syncing = true;
            amounts[index] = value;
            amount.Text = NutritionFact.FormatNumber(value);
            syncing = false;
            RefreshPreview();
        };
        amount.TextChanged += (_, e) =>
        {
            if (syncing) return;
            syncing = true;
            amounts[index] = Nutrition.TryParseAmount(e.NewTextValue, out var value) && value >= .01 ? value : null;
            if (amounts[index].HasValue) slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
            syncing = false;
            RefreshPreview();
        };
        resets.Add(() =>
        {
            amounts[index] = basis;
            slider.Value = basis;
            amount.Text = NutritionFact.FormatNumber(basis);
        });
    }

    private void RefreshPreview()
    {
        result = editor.Evaluate(amounts);
        Use.IsEnabled = result?.Allowed == true;
        Use.Opacity = Use.IsEnabled ? 1 : .5;
        Comparison.IsVisible = result != null;
        if (result == null)
        {
            Energy.Text = "Check portion sizes";
            Macros.Text = "Enter at least 0.01 for each portion.";
            Advisor.Text = "Complete the portions to check this meal.";
            Status.IsVisible = false;
            return;
        }

        var total = Recipe.TotalOf(result.Foods, f => f.Nutrition);
        Energy.Text = $"{Nutrition.FormatCalories(editor.Original.Total.Calories)} → {Nutrition.FormatCalories(total.Calories)}";
        Macros.Text = $"Protein {Nutrition.FormatGrams(total.Protein)}   Carbs {Nutrition.FormatGrams(total.Carbs)}   Fat {Nutrition.FormatGrams(total.Fat)}";
        Comparison.Show(editor.Compare(result, fields));
        Advisor.Text = result.Checks.Report.Length > 0 ? result.Checks.Report : "No applicable checks for this meal.";
        Advisor.SetDynamicResource(Label.TextColorProperty, result.Checks.Alerts.Count > 0 ? "HealthAlert" : "Accent");
        Status.Text = result.Block ?? result.Pick?.Choice.Notice;
        Status.IsVisible = !string.IsNullOrEmpty(Status.Text);
        Status.SetDynamicResource(Label.TextColorProperty, result.Checks.Alerts.Count > 0 ? "HealthAlert" : "Accent");
    }

    private void ResetClicked(object? sender, EventArgs e)
    {
        syncing = true;
        foreach (var reset in resets) reset();
        syncing = false;
        RefreshPreview();
    }

    private async void UseClicked(object? sender, EventArgs e)
    {
        if (result?.Pick is not { } pick || !Use.IsEnabled) return;
        Use.IsEnabled = false;
        accept(pick);
        await Navigation.PopAsync();
    }
}
