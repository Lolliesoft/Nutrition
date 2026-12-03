using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class SavedMealAddDialog : Window
{
    public string Destination { get; private set; } = "";
    public double Portions { get; private set; }

    public SavedMealAddDialog(Window owner, string name, DateTime date, IReadOnlyList<string> destinations, string initialMeal,
        bool planning = false)
    {
        InitializeComponent();
        Owner = owner;
        if (planning)
        {
            Title = "Add saved meal to plan";
            ConfirmAdd.Content = "Add to plan";
        }
        MealName.Text = name;
        DiaryDate.Text = date.ToString("dddd, dd MMM yyyy", CultureInfo.CurrentCulture);
        foreach (var meal in destinations)
            DestinationBox.Items.Add(new ComboBoxItem { Content = DiaryMeals.DisplayName(meal), Tag = meal });
        DestinationBox.SelectedValue = initialMeal;
        DestinationBox.IsEnabled = destinations.Count > 1;
        Loaded += (_, _) => { PortionsBox.Focus(); PortionsBox.SelectAll(); };
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        if (DestinationBox.SelectedValue is not string destination)
        {
            ValidationError.Text = "Choose a meal.";
            return;
        }
        if (!double.TryParse(PortionsBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var portions) ||
            !double.IsFinite(portions) || portions <= 0)
        {
            ValidationError.Text = "Enter a positive number of portions.";
            PortionsBox.Focus();
            return;
        }
        Destination = destination;
        Portions = portions;
        DialogResult = true;
    }
}
