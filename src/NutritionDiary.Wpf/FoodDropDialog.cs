using CalorieContext.Core;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
namespace NutritionDiary.Wpf;

public sealed class FoodDropDialog : Window
{
    readonly Food food;
    readonly ComboBox serving;
    readonly TextBox quantity;
    readonly NutritionFactsView nutritionFacts;
    readonly TextBlock error;
    readonly FoodHealthChecksView? healthChecks;
    readonly bool planningPreview;
    readonly WindowsGoalDay? dayGoals;
    readonly TextBlock goalImpact = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
    readonly Button add;
    readonly FoodHealthEvidence? evidence;
    internal Nutrients ReferenceNutrition { get; }
    public string SelectedMeal { get; private set; }
    public Serving SelectedServing { get; private set; }
    public double Quantity { get; private set; }

    public FoodDropDialog(Window owner, Food food, string meal, List<Serving> options, Serving? initialServing,
        double initialQuantity, HealthProfile? profile = null, IReadOnlyList<string>? mealOptions = null)
        : this(owner, food, meal, options, initialServing, initialQuantity,
            new FoodHealthContext(profile ?? new(), null, null, false, null, FoodHealthFacts.For(food, null)), mealOptions)
    {
    }

    internal FoodDropDialog(Window owner, Food food, string meal, List<Serving> options, Serving? initialServing,
        double initialQuantity, FoodHealthContext? health, IReadOnlyList<string>? mealOptions = null,
        RecallService? recalls = null, bool planning = false)
    {
        SetResourceReference(StyleProperty,"AppWindow");
        this.food=food;
        planningPreview = planning;
        ReferenceNutrition = health?.Facts.Nutrition ?? food.Nutrition;
        evidence = health?.Facts.Evidence;
        SelectedMeal = meal;
        SelectedServing=initialServing is not null&&options.Contains(initialServing)?initialServing:options[0];
        Quantity=initialQuantity;
        Owner=owner;Title=planning ? "Add food to meal plan" : $"Add food to {meal}";Width=480;SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        var body = new StackPanel();
        var mealLabel=new TextBlock{Text=mealOptions == null ? meal : "Meal",FontSize=13};
        mealLabel.SetResourceReference(TextBlock.ForegroundProperty,"InfoText");
        body.Children.Add(mealLabel);
        ComboBox? mealPicker = null;
        if (mealOptions != null)
        {
            mealPicker = new ComboBox();
            AutomationProperties.SetLabeledBy(mealPicker, mealLabel);
            foreach (string option in mealOptions)
            {
                var item = new ComboBoxItem { Content = DiaryMeals.DisplayName(option), Tag = option };
                mealPicker.Items.Add(item);
                if (option == meal) mealPicker.SelectedItem = item;
            }
        }
        if (mealPicker != null) body.Children.Add(mealPicker);
        body.Children.Add(new TextBlock{Text=food.Name,FontSize=18,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,14)});
        var servingLabel = new TextBlock { Text = "Serving size" };
        serving = new ComboBox { ItemsSource = options, DisplayMemberPath = "Label", SelectedItem = SelectedServing };
        AutomationProperties.SetLabeledBy(serving, servingLabel);
        body.Children.Add(servingLabel);
        body.Children.Add(serving);
        var quantityLabel = new TextBlock { Text = "Quantity", Margin = new Thickness(0, 8, 0, 0) };
        quantity = new TextBox { Text = Quantity.ToString("R", CultureInfo.CurrentCulture) };
        AutomationProperties.SetLabeledBy(quantity, quantityLabel);
        body.Children.Add(quantityLabel);
        body.Children.Add(quantity);
        if (recalls is not null && FoodRecallView.AppliesTo(food))
            body.Children.Add(new FoodRecallView(food, recalls));
        if (health is not null)
        {
            healthChecks = new FoodHealthChecksView(health, food);
            body.Children.Add(healthChecks);
        }
        if (health?.DayGoals is { } snapshot)
        {
            dayGoals = snapshot;
            body.Children.Add(goalImpact);
        }
        nutritionFacts = new NutritionFactsView { Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(nutritionFacts);

        var layout = new Grid { Margin = new Thickness(18, 14, 18, 14) };
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        error = new LiveStatusText { TextWrapping = TextWrapping.Wrap };
        error.SetResourceReference(TextBlock.ForegroundProperty,"DangerText");
        footer.Children.Add(error);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(new Button{Content="Cancel",IsCancel=true});
        add=new Button{Content=planning ? "Add to plan" : $"Add to {meal}",IsDefault=true};add.SetResourceReference(StyleProperty,"Primary");buttons.Children.Add(add);
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        if (mealPicker != null)
            mealPicker.SelectionChanged += (_, _) =>
            {
                if (mealPicker.SelectedItem is not ComboBoxItem { Tag: string value }) return;
                SelectedMeal = value;
                if (!planning) add.Content = $"Add to {value}";
                UpdatePreview();
            };
        MaxHeight = SystemParameters.WorkArea.Height;
        Content = layout;
        serving.SelectionChanged+=(_,_)=>UpdatePreview();quantity.TextChanged+=(_,_)=>UpdatePreview();
        add.Click+=(_,_)=>{if(UpdatePreview())DialogResult=true;};
        Loaded+=(_,_)=>{quantity.Focus();quantity.SelectAll();};UpdatePreview();
    }
    bool UpdatePreview()
    {
        var selected = serving.SelectedItem as Serving;
        if (!double.TryParse(quantity.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var count) ||
            !double.IsFinite(count) || count <= 0 || selected is null)
            return Invalid("Choose a serving and enter a positive quantity.");

        double factor = count * selected.Amount / food.Reference;
        if (!double.IsFinite(food.Reference) || food.Reference <= 0 || !double.IsFinite(factor) || factor <= 0)
            return Invalid("This serving or quantity is outside the supported range.");

        var nutrition = ReferenceNutrition.Scale(factor);
        if (!nutrition.IsFinite)
            return Invalid("Quantity is too large.");

        SelectedServing = selected;
        Quantity = count;
        error.Visibility = Visibility.Collapsed;
        error.Text = "";
        add.IsEnabled = true;
        nutritionFacts.SetNutrition(selected.Label, nutrition, count);
        healthChecks?.SetPortion(HealthIntegration.Convert(nutrition, evidence), SelectedMeal);
        if (dayGoals != null)
            goalImpact.Text = $"{(planningPreview ? "Projected day" : "With this portion")} · {dayGoals.Date}\n" + dayGoals.Preview(nutrition);
        return true;

        bool Invalid(string message)
        {
            goalImpact.Text = "";
            error.Visibility = Visibility.Visible;
            error.Text = message;
            nutritionFacts.SetNutrition(selected?.Label, null, quantity: null);
            healthChecks?.SetPortion(null, SelectedMeal);
            add.IsEnabled = false;
            return false;
        }
    }
}
