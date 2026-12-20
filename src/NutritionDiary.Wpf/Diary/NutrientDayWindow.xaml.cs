using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal partial class NutrientDayWindow : Window
{
    private readonly Store store;
    private readonly string date;
    private readonly List<DiaryEntry> logged, planned;
    private int selected = -1;
    private PersonalGoal[] targets;

    internal NutrientDayWindow(Window? owner, Store store, string date)
    {
        this.store = store;
        this.date = date;
        logged = store.Entries(date);
        planned = store.PlannedEntries(date);
        targets = new ReportStorage(store.TargetDatabase).ReadGoals();
        InitializeComponent();
        Owner = owner;
        Heading.Text = DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dddd, MMM d, yyyy");
        Projected.IsEnabled = planned.Count != 0;
        Projected.Checked += (_, _) => Render();
        Logged.Checked += (_, _) => Render();
        Render();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = new ReportSettingsWindow(this, store.TargetDatabase);
            if (selected >= 4) ((ComboBox)settings.FindName("Field")).SelectedIndex = selected - 4;
            settings.ShowDialog();
            targets = new ReportStorage(store.TargetDatabase).ReadGoals();
            Render();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            Note.Text = "Couldn’t read the updated settings. Reopen the diary to try again.";
        }
    }

    private void Render()
    {
        Goals.Children.Clear();
        Meals.Children.Clear();
        Details.ScrollToTop();
        bool preview = Projected.IsChecked == true;
        Note.Text = preview ? "Includes remaining meal plan portions. Each planned portion is labelled."
            : planned.Count == 0 ? "No remaining plan for this day. Missing values leave progress unrated."
            : "Shows logged food only. Choose Projected to include your planned portions.";
        if (targets.Length == 0)
        {
            Meals.Children.Add(Text("Set a nutrient goal or limit", true));
            Meals.Children.Add(Text(GoalReview.Empty));
            var setup = new Button { Content = "Set daily targets", Margin = new Thickness(0, 12, 0, 0) };
            setup.Click += Settings_Click;
            Meals.Children.Add(setup);
            return;
        }
        if (targets.All(g => g.Field != selected)) selected = targets[0].Field;
        var foods = logged.Select(entry => (Entry: entry, Planned: false));
        if (preview) foods = foods.Concat(planned.Select(entry => (Entry: entry, Planned: true)));
        var rows = foods.ToArray();
        var day = WindowsGoalDay.Create(date, targets, rows.Select(r => r.Entry));
        foreach (var b in day.Totals)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(b.Field.Name, true));
            stack.Children.Add(Text(b.Target!.Label));
            if (b.Fraction is double fraction)
            {
                var meter = new ProgressBar { Maximum = 1, Value = fraction, Height = 7, Margin = new Thickness(0, 6, 0, 4) };
                meter.SetResourceReference(ForegroundProperty, b.Met == false && b.Target.Maximum ? "DangerText" : "Accent");
                stack.Children.Add(meter);
            }
            stack.Children.Add(Text(b.ProgressText));
            var card = new Button
            {
                Content = stack, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(b.Field.Index == selected ? 2 : 1)
            };
            if (b.Field.Index == selected) card.SetResourceReference(BorderBrushProperty, "Accent");
            AutomationProperties.SetName(card, $"{b.Field.Name}, {b.Target.Label}, {b.ProgressText}. Show meal contributions.");
            card.Click += (_, _) =>
            {
                selected = b.Field.Index;
                Render();
                if (Goals.Children[Array.FindIndex(targets, x => x.Field == selected)] is Button current) current.Focus();
            };
            Goals.Children.Add(card);
        }
        var total = day.Totals.Single(b => b.Field.Index == selected);
        Meals.Children.Add(Text($"{total.Field.Name} by meal", true));
        Meals.Children.Add(Text(total.ProgressText));
        if (!total.Complete && total.Count > 0)
            Meals.Children.Add(Text("Some portions lack a value. Shares of the day are unavailable."));
        foreach (var group in rows.GroupBy(r => r.Entry.Meal))
        {
            var values = group.Select(r => (r.Entry, r.Planned, Amount: WindowsGoalDay.Values(r.Entry.Nutrition)[selected])).ToArray();
            var meal = NutrientBalance.From(total.Field, null, values.Select(r => r.Amount));
            var share = meal.ShareOf(total);
            Meals.Children.Add(new Separator { Margin = new Thickness(0, 10, 0, 10) });
            Meals.Children.Add(Text($"{group.Key} · {meal.Reading}" + (share != null ? $" · {share}" : ""), true));
            foreach (var row in values)
            {
                var food = row.Entry;
                Meals.Children.Add(Text($"{food.Name} · {(row.Amount.HasValue ? meal.Amount(row.Amount) : "Missing")}"));
                string unit = food.Serving is "g" or "mL" or "oz" ? $"{food.Quantity:G} {food.Serving}" :
                    food.Quantity == 1 ? food.Serving : $"{food.Quantity:G} × {food.Serving}";
                var portion = Text($"{(row.Planned ? "Planned" : "Logged")} · {unit}");
                portion.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
                Meals.Children.Add(portion);
            }
        }
    }

    private static TextBlock Text(string text, bool heading = false) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 16 : 13,
        FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 2, 0, 2)
    };
}
