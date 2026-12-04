using CalorieContext.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

public sealed class DiaryFoodEditDialog : Window
{
    private readonly DiaryServingEdit plan;
    private readonly HealthProfile profile;
    private readonly ComboBox serving, meal;
    private readonly TextBox quantity;
    private readonly TextBlock error;
    private readonly HealthGuidanceView? guidance;
    private readonly NutritionFactsView nutritionFacts;
    private readonly Button apply;

    public Serving SelectedServing { get; private set; }
    public double Quantity { get; private set; }
    public string Meal { get; private set; }

    public DiaryFoodEditDialog(Window owner, DiaryServingEdit plan, IEnumerable<string> meals, HealthProfile profile)
        : this(owner, plan, meals, profile, planning: false)
    {
    }

    internal DiaryFoodEditDialog(Window owner, DiaryServingEdit plan, IEnumerable<string> meals, HealthProfile profile, bool planning)
    {
        SetResourceReference(StyleProperty, "AppWindow");
        this.plan = plan;
        this.profile = profile;
        var row = plan.Original;
        SelectedServing = plan.Initial;
        Quantity = row.Quantity;
        Meal = row.Meal;
        Owner = owner;
        Title = planning ? "CalorieContext — Edit draft food" : "CalorieContext — Edit food entry";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = row.Name, FontSize = 18, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
        });

        meal = new ComboBox { ItemsSource = meals.Append(row.Meal).Distinct().ToArray(), SelectedItem = row.Meal };
        quantity = new TextBox { Text = row.Quantity.ToString("G", CultureInfo.CurrentCulture) };
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fields.Children.Add(LabeledField("Meal", meal, new Thickness(0, 0, 8, 0)));
        var quantityField = LabeledField("Quantity (e.g. 0.5 for half a serving)", quantity);
        Grid.SetColumn(quantityField, 1);
        fields.Children.Add(quantityField);
        body.Children.Add(fields);

        serving = new ComboBox
        {
            ItemsSource = plan.Options, DisplayMemberPath = nameof(Serving.Label),
            SelectedItem = plan.Initial, IsEnabled = plan.Options.Count > 1
        };
        body.Children.Add(LabeledField("Serving size", serving, new Thickness(0, 5, 0, 0)));
        if (!plan.Verified)
        {
            var warning = new TextBlock
            {
                Text = "Quantity changes use the original serving and saved nutrition for this entry.",
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(3, 4, 3, 0)
            };
            warning.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            body.Children.Add(warning);
        }

        var previous = new TextBlock
        {
            Text = $"{NutritionFactsView.FormatAmount(row.Calories)} Calories " + (planning ? "in the draft portion" : "previously logged"),
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6)
        };
        previous.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        body.Children.Add(previous);
        nutritionFacts = new NutritionFactsView();
        body.Children.Add(nutritionFacts);

        if (profile.Enabled)
        {
            guidance = new HealthGuidanceView { Compact = true };
            body.Children.Add(new Expander
            {
                Header = "Health guidance — updated portion", Margin = new Thickness(0, 5, 0, 0),
                Content = new ScrollViewer { Content = guidance, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });
        }

        var layout = new Grid { Margin = new Thickness(18, 14, 18, 14) };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerText");
        footer.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        apply = new Button { Content = "Apply", IsDefault = true, MinWidth = 90 };
        apply.SetResourceReference(StyleProperty, "Primary");
        buttons.Children.Add(apply);
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 });
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        Content = layout;

        serving.SelectionChanged += (_, _) => Preview();
        meal.SelectionChanged += (_, _) => Preview();
        quantity.TextChanged += (_, _) => Preview();
        apply.Click += (_, _) => { if (Preview()) DialogResult = true; };
        Loaded += (_, _) => { quantity.Focus(); quantity.SelectAll(); };
        Preview();
    }

    private static StackPanel LabeledField(string text, FrameworkElement input, Thickness margin = default)
    {
        var panel = new StackPanel { Margin = margin };
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLabeledBy(input, label);
        panel.Children.Add(label);
        panel.Children.Add(input);
        return panel;
    }

    private bool Preview()
    {
        var selected = serving.SelectedItem as Serving;
        try
        {
            if (selected is null || meal.SelectedItem is not string destination ||
                !double.TryParse(quantity.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double count))
                throw new ArgumentException("Choose a serving and enter a positive quantity.");

            var nutrition = plan.Calculate(selected, count);
            SelectedServing = selected;
            Quantity = count;
            Meal = destination;
            nutritionFacts.SetNutrition(selected.Label, nutrition, count);
            guidance?.ShowNotes(HealthAdvisor.Evaluate(profile, HealthIntegration.Convert(nutrition), foodName: plan.Original.Name));
            error.Visibility = Visibility.Collapsed;
            apply.IsEnabled = true;
            return true;
        }
        catch (ArgumentException ex)
        {
            nutritionFacts.SetNutrition(selected?.Label, null, quantity: null);
            error.Text = ex.Message;
            error.Visibility = Visibility.Visible;
            guidance?.Children.Clear();
            apply.IsEnabled = false;
            return false;
        }
    }
}
