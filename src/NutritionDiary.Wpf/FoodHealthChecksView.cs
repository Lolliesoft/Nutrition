using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace NutritionDiary.Wpf;

internal sealed record FoodHealthContext(HealthProfile Profile, HealthNutrition? Logged, DateOnly? Date,
    bool IsTrigger, Action<bool>? SaveTrigger, FoodHealthFacts Facts, FoodSafetyAssessment? Safety = null)
{
    internal WindowsGoalDay? DayGoals { get; init; }
    public IReadOnlyDictionary<string, double?>? MealCarbs { get; init; }
}

internal sealed class FoodHealthChecksView : Border
{
    private readonly FoodHealthContext context;
    private readonly string foodName;
    private readonly PortionHealthCheck? foodSafetyCheck;
    private readonly FoodSafetyEvidence product;
    private readonly StackPanel rows = new();
    private readonly StackPanel warnings = new();
    private readonly StackPanel summary = new() { Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock prompt = Text("Enter a valid serving and quantity to see health checks.", muted: true);
    private readonly Dictionary<string, CheckRow> controls = new();
    private HealthNutrition? portion;
    private string? selectedMeal;
    private bool isTrigger;

    public FoodHealthChecksView(FoodHealthContext context, Food food)
    {
        this.context = context;
        foodName = food.Name;
        var safety = context.Safety ?? FoodSafety.Assess(context.Profile.FoodSafety, new(food.Name, food.Source, null,
            food.MarketCountry, food.Published, context.Facts.Evidence)
        {
            AddedSugars = context.Facts.Nutrition.AddedSugars,
            IsGeneric = food.Kind == "Generic"
        });
        product = safety.Evidence;
        foodSafetyCheck = CreateFoodSafetyCheck(safety);
        isTrigger = context.IsTrigger;
        SetResourceReference(StyleProperty, "Panel");
        Padding = new Thickness(11, 8, 11, 4);
        Margin = new Thickness(0, 8, 0, 3);

        var header = new StackPanel();
        var heading = new DockPanel();
        if (context.Date is DateOnly date)
        {
            var day = Text(date.ToString("MMM d, yyyy"), muted: true);
            day.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(day, Dock.Right);
            heading.Children.Add(day);
        }
        var title = Text("Health checks", 15, emphasis: true);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        heading.Children.Add(title);
        header.Children.Add(heading);
        header.Children.Add(summary);

        var body = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        body.Children.Add(prompt);
        body.Children.Add(warnings);
        body.Children.Add(rows);
        var expander = new Expander
        {
            Header = header, Content = body, IsExpanded = false, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetName(expander, "Health checks");
        expander.Expanded += (_, _) =>
        {
            summary.Visibility = Visibility.Collapsed;
            body.Visibility = Visibility.Visible;
        };
        expander.Collapsed += (_, _) =>
        {
            body.Visibility = Visibility.Collapsed;
            summary.Visibility = Visibility.Visible;
        };
        Child = expander;
    }

    public void SetPortion(HealthNutrition? nutrition, string? meal)
    {
        portion = nutrition;
        selectedMeal = meal;
        rows.Visibility = nutrition is null ? Visibility.Collapsed : Visibility.Visible;
        prompt.Visibility = nutrition is null ? Visibility.Visible : Visibility.Collapsed;
        warnings.Children.Clear();
        warnings.Visibility = nutrition is null ? Visibility.Collapsed : Visibility.Visible;
        IReadOnlyList<NutritionWarning> servingWarnings = nutrition is null ? [] : HealthAdvisor.ServingWarnings(nutrition);
        Visibility = context.Profile.Enabled || foodSafetyCheck is not null || servingWarnings.Count > 0 || isTrigger || nutrition?.Oxalate is not null
            ? Visibility.Visible : Visibility.Collapsed;
        var mealContext = meal is not null && context.MealCarbs is not null
            ? new MealCarbohydrates(meal, context.MealCarbs.GetValueOrDefault(meal, 0d)) : null;
        IReadOnlyList<PortionHealthCheck> checks = nutrition is null ? []
            : HealthAdvisor.CheckPortion(context.Profile, context.Logged, nutrition, foodName, isTrigger, product, mealContext);
        if (nutrition is not null && foodSafetyCheck is not null) checks = [.. checks, foodSafetyCheck];
        UpdateSummary(nutrition, servingWarnings, checks);
        if (nutrition is null) return;

        foreach (var warning in servingWarnings)
        {
            var line = Text($"!  {warning.Summary}", emphasis: true);
            line.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            warnings.Children.Add(line);
        }
        if (servingWarnings.Count > 0)
        {
            warnings.Children.Add(HealthGuidanceView.ReferenceLink(HealthAdvisor.NutritionLabelSource));
            if (servingWarnings.Any(warning => warning.Nutrient == "added sugar") && nutrition.Sources?.AddedSugars is NutrientSource source)
                warnings.Children.Add(source.AsReference() is HealthReference reference
                    ? HealthGuidanceView.ReferenceLink(reference) : Text(source.Title, muted: true));
        }
        if (isTrigger && !context.Profile.Digestive)
        {
            var problem = Text("!  Marked as a personal problem food", emphasis: true);
            problem.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            warnings.Children.Add(problem);
        }
        if (!context.Profile.Stones && nutrition.Oxalate is double oxalate)
        {
            warnings.Children.Add(Text($"Estimated oxalate {oxalate:0.##} mg", muted: true));
            if (nutrition.Evidence?.OxalateSource is HealthReference source)
                warnings.Children.Add(HealthGuidanceView.ReferenceLink(source));
        }

        foreach (var check in checks)
        {
            if (!controls.TryGetValue(check.Condition, out var row))
            {
                row = AddRow(check);
                controls.Add(check.Condition, row);
            }

            var (symbol, colorResource) = check.Status switch
            {
                PortionHealthStatus.WithinTarget => ("✓", "PositiveText"),
                PortionHealthStatus.Review => ("!", "WarningText"),
                PortionHealthStatus.OverTarget or PortionHealthStatus.LabelWarning => ("×", "DangerText"),
                _ => ("—", "MutedText")
            };
            row.Symbol.Text = symbol;
            row.Symbol.SetResourceReference(TextBlock.ForegroundProperty, colorResource);
            row.Label.Text = check.Label;
            row.Label.SetResourceReference(TextBlock.ForegroundProperty, colorResource);
            row.Reason.Text = check.Reason;
            row.Calculations.Text = string.Join("\n", check.Calculations);
            if (row.Trigger is not null)
                row.Trigger.Content = isTrigger ? "Remove problem mark" : "Mark as problem food";
        }
    }

    private void UpdateSummary(HealthNutrition? nutrition, IReadOnlyList<NutritionWarning> servingWarnings,
        IReadOnlyList<PortionHealthCheck> checks)
    {
        summary.Children.Clear();
        if (nutrition is null)
        {
            AddLine(prompt.Text, "MutedText");
            return;
        }

        var labelWarnings = checks.Where(check => check.Status == PortionHealthStatus.LabelWarning).ToArray();
        if (labelWarnings.Length > 0)
        {
            string more = labelWarnings.Length > 1 ? $" · +{labelWarnings.Length - 1} more" : "";
            AddLine($"×  {labelWarnings[0].Condition} · {labelWarnings[0].Label}{more}", "DangerText");
        }
        else if (checks.Where(check => check.HighlightInSummary).MaxBy(check => check.Status) is PortionHealthCheck priority)
        {
            bool review = priority.Status == PortionHealthStatus.Review;
            AddLine($"{(review ? "!  " : "")}{priority.Condition} · {priority.Label}", review ? "WarningText" : "MutedText");
        }

        if (servingWarnings.Count > 0)
        {
            var mainWarning = servingWarnings.MaxBy(warning => warning.DailyValueFraction)!;
            string more = servingWarnings.Count > 1 ? $" · +{servingWarnings.Count - 1} more" : "";
            AddLine($"!  {mainWarning.Summary}{more}", "WarningText");
        }

        var exceeded = checks.Where(check => check.Status == PortionHealthStatus.OverTarget)
            .Select(check => check.Label).Distinct().ToArray();
        if (exceeded.Length > 0) AddLine($"×  {string.Join(" · ", exceeded)}", "DangerText");
        if (isTrigger) AddLine("!  Marked as a personal problem food", "WarningText");
        if (foodSafetyCheck is not null)
        {
            bool review = foodSafetyCheck.Status == PortionHealthStatus.Review;
            AddLine($"{(review ? "!  " : "")}Food safety · {foodSafetyCheck.Label}", review ? "WarningText" : "MutedText");
        }

        if (summary.Children.Count == 0)
        {
            var reviews = checks.Where(check => check.Status == PortionHealthStatus.Review).ToArray();
            if (reviews.Length > 0)
            {
                string more = reviews.Length > 1 ? $" · +{reviews.Length - 1} more" : "";
                AddLine($"!  {reviews[0].Condition} · {reviews[0].Label}{more}", "WarningText");
            }
            else if (nutrition.Oxalate is double oxalate)
                AddLine($"Estimated oxalate {oxalate:0.##} mg", "MutedText");
            else
            {
                int unknown = checks.Count(check => check.Status == PortionHealthStatus.Unknown);
                string coverage = unknown > 0 ? $" · {unknown} unknown" : "";
                string count = checks.Count == 1 ? "1 condition" : $"{checks.Count} conditions";
                AddLine($"{count}{coverage}", "MutedText");
            }
        }

        void AddLine(string message, string color)
        {
            var line = Text(message, emphasis: color != "MutedText");
            line.SetResourceReference(TextBlock.ForegroundProperty, color);
            summary.Children.Add(line);
        }
    }

    private static PortionHealthCheck? CreateFoodSafetyCheck(FoodSafetyAssessment safety)
    {
        var alerts = safety.Alerts.OrderByDescending(alert => alert.Review).ToArray();
        if (alerts.Length == 0)
            return safety.IngredientListUnavailable ? new("Food safety", PortionHealthStatus.Unknown, "Ingredient list unavailable",
                "Check the current package.", [], safety.Notes()) : null;
        var primary = alerts[0];
        string title = alerts.Length == 1 ? primary.Title : $"{primary.Title} · +{alerts.Length - 1} more";
        string reason = alerts.Length == 1 ? primary.Evidence : string.Join(" · ", alerts.Skip(1).Select(alert => alert.Title));
        return new("Food safety", primary.Review ? PortionHealthStatus.Review : PortionHealthStatus.Unknown, title, reason, [], safety.Notes());
    }

    private CheckRow AddRow(PortionHealthCheck check)
    {
        var separator = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 0, 6) };
        separator.SetResourceReference(BorderBrushProperty, "BorderLine");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        separator.Child = grid;
        rows.Children.Add(separator);

        var symbol = Text("", 16, emphasis: true);
        symbol.Margin = new Thickness(0, -2, 0, 0);
        grid.Children.Add(symbol);

        var body = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        var labels = new WrapPanel();
        var condition = Text(check.Condition, 13, emphasis: true);
        condition.Margin = new Thickness(0, 0, 8, 0);
        var label = Text("", 13, emphasis: true);
        labels.Children.Add(condition);
        labels.Children.Add(label);
        body.Children.Add(labels);
        var reason = Text("", muted: true);
        body.Children.Add(reason);

        Button? trigger = null;
        if (check.AllowsTriggerMark && context.SaveTrigger is Action<bool> save)
        {
            trigger = ActionButton("");
            trigger.HorizontalAlignment = HorizontalAlignment.Left;
            trigger.Margin = new Thickness(0, 4, 0, 0);
            AutomationProperties.SetHelpText(trigger, "Saves this food in your Problem Foods library.");
            trigger.Click += (_, _) =>
            {
                bool marked = !isTrigger;
                try { save(marked); }
                catch (SqliteException ex)
                {
                    MessageBox.Show(Window.GetWindow(this), $"The trigger mark could not be saved.\n\n{ex.Message}",
                        "Food trigger", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                isTrigger = marked;
                SetPortion(portion, selectedMeal);
            };
            body.Children.Add(trigger);
        }

        var detail = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 7, 0, 0) };
        var calculations = Text("");
        if (check.Calculations.Count > 0)
        {
            detail.Children.Add(calculations);
            var rule = Text($"A portion that fits and uses at least {HealthAdvisor.PortionReviewFraction:P0} of the remaining personal target is flagged for review.", muted: true);
            rule.Margin = new Thickness(0, 4, 0, 6);
            detail.Children.Add(rule);
        }
        var guidance = new HealthGuidanceView { Compact = true };
        guidance.ShowNotes(check.Guidance);
        detail.Children.Add(guidance);
        body.Children.Add(detail);

        var why = ActionButton("Why?");
        why.VerticalAlignment = VerticalAlignment.Top;
        AutomationProperties.SetName(why, $"Why this check for {check.Condition}?");
        Grid.SetColumn(why, 2);
        grid.Children.Add(why);
        why.Click += (_, _) =>
        {
            bool opening = detail.Visibility == Visibility.Collapsed;
            detail.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            why.Content = opening ? "Hide" : "Why?";
            AutomationProperties.SetName(why, opening ? $"Hide details for {check.Condition}" : $"Why this check for {check.Condition}?");
        };

        return new(symbol, label, reason, calculations, trigger);
    }

    private static TextBlock Text(string content, double size = 12, bool emphasis = false, bool muted = false)
    {
        var text = new TextBlock { Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (emphasis) text.FontWeight = FontWeights.SemiBold;
        if (muted) text.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        return text;
    }

    private static Button ActionButton(string content)
    {
        var button = new Button { Content = content, Margin = new Thickness(0), MinHeight = 24, Padding = new Thickness(6, 2, 6, 2), FontSize = 12 };
        button.SetResourceReference(StyleProperty, "DiaryDialogButton");
        return button;
    }

    private sealed record CheckRow(TextBlock Symbol, TextBlock Label, TextBlock Reason, TextBlock Calculations, Button? Trigger);
}
