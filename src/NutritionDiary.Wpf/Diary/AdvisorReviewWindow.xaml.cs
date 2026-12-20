using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal partial class AdvisorReviewWindow : Window
{
    private readonly Store store;
    private readonly DateOnly date;
    private readonly Func<HealthProfile> activeProfile;
    private readonly Action<Window> editChecks;
    private AdvisorReview review = null!;
    private ReviewRule? selection;
    private int days = 1;
    internal DateOnly? OpenDate { get; private set; }

    internal AdvisorReviewWindow(Window? owner, Store store, DateOnly date, Func<HealthProfile> profile, Action<Window> edit)
    {
        this.store = store;
        this.date = date;
        activeProfile = profile;
        editChecks = edit;
        InitializeComponent();
        Owner = owner;
        Reload();
        Daily.Checked += (_, _) => PeriodChanged(1);
        Week.Checked += (_, _) => PeriodChanged(7);
        Month.Checked += (_, _) => PeriodChanged(30);
        Projected.Checked += (_, _) => Render();
        Consumed.Checked += (_, _) => Render();
    }

    private void Reload()
    {
        var profile = activeProfile();
        using (var tx = store.TargetDatabase.BeginTransaction(deferred: true))
            review = MonthlyFoodStorage.ReadReview(tx, date, false, ReviewRule.FromProfile(profile),
                profile.Diabetes ? profile.MealCarbohydrateBudget : null);
        Projected.IsEnabled = review.PlannedCount > 0;
        if (!Projected.IsEnabled) Consumed.IsChecked = true;
        Render();
    }

    private void PeriodChanged(int count)
    {
        days = count;
        Mode.Visibility = count == 1 ? Visibility.Visible : Visibility.Collapsed;
        Consumed.IsChecked = true;
        Render();
    }

    private void Render()
    {
        bool projected = days == 1 && Projected.IsChecked == true;
        Period.Text = review.Period(days);
        Status.Text = review.Scope(days, projected) + " Comparisons use your current settings for all dates.";
        Checks.Children.Clear();
        Details.Children.Clear();
        DetailScroll.ScrollToTop();
        var results = review.Results(days, projected);
        if (results.Length == 0)
        {
            selection = null;
            Checks.Children.Add(Text("No numeric checks yet", true));
            Details.Children.Add(Text("Choose what to review", true));
            Details.Children.Add(Text("Set a daily nutrient target or enter a value for an enabled Health Advisor check. You can use either or both."));
            Status.Text = "This review uses the food and settings in this diary.";
            return;
        }
        var current = results.FirstOrDefault(r => r.Rule == selection)
            ?? results.FirstOrDefault(r => selection != null && r.Rule.Target.Field == selection.Target.Field &&
                r.Rule.PerMeal == selection.PerMeal && (r.Rule.Source & selection.Source) != 0) ?? results[0];
        selection = current.Rule;
        foreach (var result in results)
        {
            var rule = result.Rule;
            var labels = new StackPanel();
            labels.Children.Add(Text(rule.Title, true));
            labels.Children.Add(Text(rule.Reference, brush: "MutedText"));
            labels.Children.Add(Text(result.Summary, brush: result.Over > 0 ? "DangerText" : null));
            if (rule.Difference != null) labels.Children.Add(Text("Check settings", brush: "DangerText"));
            var card = new Button
            {
                Content = labels, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 7, 12, 7),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(rule == selection ? 2 : 1)
            };
            if (rule == selection) card.SetResourceReference(BorderBrushProperty, "Accent");
            AutomationProperties.SetName(card, $"{rule.Title}, {rule.Reference}. {result.Summary}. Show details.");
            card.Click += (_, _) =>
            {
                selection = rule;
                Render();
                ((Button)Checks.Children[Array.IndexOf(results, result)]).Focus();
            };
            Checks.Children.Add(card);
        }
        int index = Array.IndexOf(results, current);
        var active = (Button)Checks.Children[index];
        active.Loaded += (_, _) => active.BringIntoView();
        Details.Children.Add(Text(current.Rule.Title, true));
        Details.Children.Add(Text(current.Rule.Reference, brush: "MutedText"));
        Details.Children.Add(Text(current.Summary, true, current.Over > 0 ? "DangerText" : null));
        if (current.Rule.Difference != null) Details.Children.Add(Text(current.Rule.Difference, brush: "DangerText"));
        if (days > 1) Details.Children.Add(Text(current.Comparison ?? "Comparisons need two complete totals in each period."));
        if (current.Pattern != null) Details.Children.Add(Text(current.Pattern));
        if (current.Missing != null) Details.Children.Add(Text(current.Missing, brush: "MutedText"));
        if (days == 1 && !current.Rule.PerMeal && current.Readings.Length == 1)
            Portions(Details, current.Rule, current.Readings[0]);
        else foreach (var reading in current.Readings)
        {
            var group = new Expander { Header = Text($"{reading.Title}   ·   {reading.Outcome}"), Margin = new Thickness(0, 7, 0, 0) };
            group.Expanded += (_, _) =>
            {
                if (group.Content != null) return;
                var list = new StackPanel { Margin = new Thickness(18, 2, 3, 6) };
                Portions(list, current.Rule, reading);
                group.Content = list;
            };
            Details.Children.Add(group);
        }
    }

    private void Portions(StackPanel list, ReviewRule rule, ReviewReading reading)
    {
        var open = SmallButton($"Open diary · {reading.Day:MMM d}");
        open.Click += (_, _) => { OpenDate = reading.Day; Close(); };
        list.Children.Add(open);
        foreach (var p in reading.Foods.OrderBy(f => f.Value(rule).HasValue).ThenByDescending(f => f.Value(rule)))
        {
            list.Children.Add(new Separator { Margin = new Thickness(0, 7, 0, 7) });
            string value = p.Value(rule) is double n ? reading.Balance.Amount(n) : "Missing";
            if (reading.Balance.Total is > 0) value += $" · {p.Value(rule) / reading.Balance.Known:0.#%} of total";
            list.Children.Add(Text($"{p.Food.Name} · {value}", true));
            list.Children.Add(Text(p.Caption, brush: "MutedText"));
            if (p.Value(rule) != null) continue;
            if (p.Planned) list.Children.Add(Text("Review this planned food in Meal planner."));
            else
            {
                var fix = SmallButton($"Enter {rule.Field.Name.ToLowerInvariant()} for this portion");
                fix.Click += (_, _) => Edit(() =>
                    new NutrientCorrectionWindow(this, store.TargetDatabase, p.Food.Id, rule.Field.Name).ShowDialog());
                list.Children.Add(fix);
            }
        }
    }

    private void Targets_Click(object sender, RoutedEventArgs e) => Edit(() =>
    {
        var dialog = new ReportSettingsWindow(this, store.TargetDatabase);
        if (selection?.Target.Field is >= 4) ((ComboBox)dialog.FindName("Field")).SelectedIndex = selection.Target.Field - 4;
        dialog.ShowDialog();
    });

    private void Checks_Click(object sender, RoutedEventArgs e) => Edit(() => editChecks(this));

    private void Edit(Action action)
    {
        try
        {
            action();
            Reload();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException)
        {
            Status.Text = "Couldn’t refresh the review. Close this window and reopen the diary.";
            Details.Children.Clear();
            Checks.Children.Clear();
            Mode.IsEnabled = Daily.IsEnabled = Week.IsEnabled = Month.IsEnabled = false;
        }
    }

    private static TextBlock Text(string text, bool heading = false, string? brush = null)
    {
        var label = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = heading ? 16 : 14,
            FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 2, 0, 3)
        };
        if (brush != null) label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return label;
    }

    private static Button SmallButton(string text) => new()
    {
        Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 3)
    };
}
