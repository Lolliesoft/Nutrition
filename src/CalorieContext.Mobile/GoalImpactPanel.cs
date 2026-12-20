using CalorieContext.Core;

namespace CalorieContext.Mobile;

// Reuse the selected day's snapshot as the amount is typed. No database queries during edits.
internal sealed class GoalImpactPanel
{
    private readonly VerticalStackLayout host;
    private readonly GoalBaseline[] goals;
    private readonly List<(Label left, Label? right)> rows = [];
    private readonly Label heading = new() { FontAttributes = FontAttributes.Bold };
    private readonly bool planned;
    private readonly bool comparing;

    internal GoalImpactPanel(VerticalStackLayout host, GoalBaseline[] goals, bool planned, bool comparing = false)
    {
        this.host = host;
        this.goals = goals;
        this.planned = planned;
        this.comparing = comparing;
        host.Children.Clear();
        host.IsVisible = false;
        if (goals.Length == 0) return;
        var stack = new VerticalStackLayout { Spacing = 8 };
        var card = new Border { Content = stack };
        card.SetDynamicResource(VisualElement.StyleProperty, "ReviewCard");
        host.Add(card);
        stack.Add(heading);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        var extra = new VerticalStackLayout { Spacing = 8, IsVisible = false };
        foreach (var goal in goals)
        {
            var group = rows.Count < 3 ? stack : extra;
            var title = new Label { Text = $"{goal.Nutrient.Name} · {goal.Balance.Target!.Label}" };
            title.SetDynamicResource(VisualElement.StyleProperty, "Caption");
            group.Add(title);
            var first = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold };
            Label? second = null;
            if (comparing)
            {
                var pair = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
                second = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold };
                pair.Add(first);
                pair.Add(second, 1);
                group.Add(pair);
            }
            else group.Add(first);
            rows.Add((first, second));
        }
        if (extra.Children.Count > 0)
        {
            var more = new Button { Text = $"Show {extra.Children.Count / 2} more targets" };
            more.SetDynamicResource(VisualElement.StyleProperty, "SecondaryButton");
            more.Clicked += (_, _) =>
            {
                extra.IsVisible = !extra.IsVisible;
                more.Text = extra.IsVisible ? "Show fewer targets" : $"Show {extra.Children.Count / 2} more targets";
            };
            stack.Add(extra);
            stack.Add(more);
        }
    }

    internal void Update(Nutrition? portion, Nutrition? right = null, string? basis = null)
    {
        host.IsVisible = goals.Length > 0 && portion.HasValue;
        if (portion is not Nutrition left) return;
        string mode = planned ? "Projected day" : "Daily targets";
        heading.Text = comparing ? $"{mode} · adding either {basis}" : $"{mode} · with this portion";
        for (int i = 0; i < goals.Length; i++)
        {
            var goal = goals[i];
            Show(rows[i].left, goal.Including(left), comparing ? "Left" : "");
            if (right.HasValue && rows[i].right is Label label)
                Show(label, goal.Including(right.Value), "Right");
        }
    }

    private static void Show(Label label, PortionImpact impact, string side)
    {
        string amount = impact.Before.Amount(impact.Value);
        label.Text = side == "" ? $"{amount} → {impact.Result}" : $"{side} · {impact.Result}";
        var after = impact.After;
        label.SetDynamicResource(Label.TextColorProperty, after.Met switch
        {
            null => "InactiveTabText", true => "MealProteinText",
            false when after.Target!.Maximum => "HealthAlert", _ => "MealCarbsText"
        });
        SemanticProperties.SetDescription(label, $"{side} {impact.Change}, day after adding {impact.Result}");
    }

    internal void AddRecipeSizer(Nutrition serving, Action<double> select, GoalBaseline[] advisorLimits)
    {
        if (goals.Length == 0) return;
        var perServing = goals.Concat(advisorLimits).Select(g => g.Including(serving)).ToArray();
        var options = perServing.Where(x => x.Before.Target?.Maximum == false && x.Before.Gap is > 0 && x.Value is > 0).ToArray();
        if (options.Length == 0) return;
        var panel = new VerticalStackLayout { Spacing = 6 };
        var title = new Label { Text = "Explore recipe servings", FontAttributes = FontAttributes.Bold };
        var picker = new Picker { Title = "Choose a daily goal", ItemsSource = options.Select(x =>
            $"{x.Before.Field.Name} · {x.Before.Amount(x.Before.Gap)} to goal").ToArray() };
        var note = new Label();
        note.SetDynamicResource(VisualElement.StyleProperty, "Caption");
        var apply = new Button { LineBreakMode = LineBreakMode.WordWrap };
        apply.SetDynamicResource(VisualElement.StyleProperty, "SecondaryButton");
        double? suggestion = null;
        picker.SelectedIndexChanged += (_, _) =>
        {
            suggestion = picker.SelectedIndex < 0 ? null : ServingOptions.Closest(perServing, options[picker.SelectedIndex].Before.Field.Index);
            apply.IsVisible = suggestion.HasValue;
            if (suggestion is double count)
            {
                apply.Text = $"Preview {Recipe.DescribeServings(count)}";
                note.Text = "Closest portion in ¼-serving steps up to 4 servings, checking your daily personal and Advisor limits. Review before saving.";
            }
            else note.Text = "No closer portion from ¼ to 4 servings fits the recorded limits, or a limit has missing data.";
        };
        apply.Clicked += (_, _) => { if (suggestion.HasValue) select(suggestion.Value); };
        panel.Add(title);
        panel.Add(picker);
        panel.Add(note);
        panel.Add(apply);
        host.Add(panel);
        picker.SelectedIndex = 0;
    }
}
