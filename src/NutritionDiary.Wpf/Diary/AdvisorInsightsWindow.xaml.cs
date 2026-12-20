using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace NutritionDiary.Wpf;

internal partial class AdvisorInsightsWindow : Window
{
    private readonly Store store;
    private readonly DateOnly end;
    private readonly Func<HealthProfile> activeProfile;
    private readonly Action<Window> editChecks;
    private AdvisorInsights report = null!;
    private ReviewRule? selected;
    private string? food;
    private int gapStart;
    private DateOnly? planFocus;
    internal DateOnly? OpenDate { get; private set; }
    internal DateOnly? PlanDate { get; private set; }

    internal AdvisorInsightsWindow(Window? owner, Store store, DateOnly end, Func<HealthProfile> profile, Action<Window> edit)
    {
        this.store = store;
        this.end = end;
        activeProfile = profile;
        editChecks = edit;
        InitializeComponent();
        Owner = owner;
        Reload();
        Week.Checked += (_, _) => Change(() => gapStart = 0);
        Month.Checked += (_, _) => Change(() => gapStart = 0);
        foreach (var button in new[] { Patterns, Gaps, Plans })
            button.Checked += (_, _) => { Sidebar.ScrollToTop(); Render(); };
    }

    private void Reload()
    {
        var profile = activeProfile();
        using (var tx = store.TargetDatabase.BeginTransaction(deferred: true))
            report = MonthlyFoodStorage.ReadInsights(tx, end, Month.IsChecked == true ? 30 : 7, false,
                ReviewRule.FromProfile(profile), profile.Diabetes ? profile.MealCarbohydrateBudget : null);
        Render();
    }

    private void Render()
    {
        bool plans = Plans.IsChecked == true;
        Preview.IsEnabled = !plans && report.Patterns.Length > 0;
        Ranges.Visibility = plans ? Visibility.Collapsed : Visibility.Visible;
        Items.Children.Clear();
        Details.Children.Clear();
        DetailScroll.ScrollToTop();
        Period.Text = plans ? report.PlanPeriod : report.Period;
        Status.Text = plans ? "Projected totals combine logged food and remaining drafts. Meal limits apply to meals with drafts." :
            report.Coverage + ". " + AdvisorInsights.Footnote;
        if (plans) ShowPlans();
        else if (report.Patterns.Length == 0)
        {
            Items.Children.Add(Text("No numeric checks", true));
            Details.Children.Add(Text("Choose what to review", true));
            Details.Children.Add(Text("Add a daily nutrient target or enter a value for an enabled Advisor check. You can also review planned meals."));
        }
        else if (Gaps.IsChecked == true) ShowGaps();
        else ShowPatterns();
    }

    private static TextBlock Text(string text, bool title = false, string? color = null)
    {
        var block = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4),
            FontSize = title ? 16 : 14, FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal
        };
        if (color != null) block.SetResourceReference(ForegroundProperty, color);
        return block;
    }

    private static Button Link(string label, Action click)
    {
        var b = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 6, 6) };
        b.Click += (_, _) => click();
        return b;
    }

    private void Option(string title, string line, string note, bool active, Action click)
    {
        var labels = new StackPanel();
        labels.Children.Add(Text(title, true));
        labels.Children.Add(Text(line));
        if (note.Length > 0) labels.Children.Add(Text(note, color: "MutedText"));
        var b = new Button
        {
            Content = labels, Margin = new Thickness(0, 0, 0, 7), Padding = new Thickness(11, 6, 10, 6),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(active ? 2 : 1)
        };
        if (active) b.SetResourceReference(BorderBrushProperty, "Accent");
        AutomationProperties.SetName(b, $"{title}. {line}. {note}" + (active ? " Selected." : ""));
        var index = Items.Children.Count;
        b.Click += (_, _) => { click(); Render(); Items.Children[index].Focus(); };
        Items.Children.Add(b);
    }

    private void ShowPatterns()
    {
        var check = report.Patterns.FirstOrDefault(p => p.Rule == selected) ?? report.Patterns[0];
        selected = check.Rule;
        foreach (var p in report.Patterns)
            Option(p.Rule.Title, p.Summary, p.Rule.Reference + (p.Coverage == null ? "" : "\n" + p.Coverage),
                p == check, () => selected = p.Rule);
        Details.Children.Add(Text($"{check.Rule.Title} · {check.Rule.Reference}", true));
        if (check.Rule.Difference != null) Details.Children.Add(Text(check.Rule.Difference, color: "DangerText"));
        if (report.LoggedDays == 0)
        {
            Details.Children.Add(Text("No food logged during this period. Choose a different range or open your diary."));
            Details.Children.Add(OpenDay(end));
            return;
        }
        Details.Children.Add(Text(check.Summary + (check.Coverage == null ? "" : $" · {check.Coverage}")));
        Details.Children.Add(Text(check.Comparison, color: "MutedText"));
        var grid = new UniformGrid { Columns = 7, Margin = new Thickness(0, 9, 0, 4) };
        var readings = new StackPanel();
        foreach (var date in check.Dates)
        {
            var cell = new Button
            {
                Content = $"{date.Day:dd}  {date.Mark}", Margin = new Thickness(2), Padding = new Thickness(1, 7, 1, 7),
                FontWeight = FontWeights.SemiBold, FontSize = 14, ToolTip = date.Caption
            };
            cell.SetResourceReference(ForegroundProperty, !date.Logged ? "MutedText" :
                date.Outside ? "DangerText" : date.Complete ? "PositiveText" : "Ink");
            AutomationProperties.SetName(cell, $"{date.Caption}. Show portions.");
            cell.Click += (_, _) =>
            {
                foreach (Button other in grid.Children) other.ClearValue(BorderBrushProperty);
                cell.SetResourceReference(BorderBrushProperty, "Accent");
                readings.Children.Clear();
                readings.Children.Add(Text(date.Caption, true));
                readings.Children.Add(OpenDay(date.Day));
                foreach (var r in date.Readings.OrderBy(r => r.Priority))
                {
                    readings.Children.Add(Text((r.Meal == null ? "" : $"{r.Meal} · ") + r.Outcome, true));
                    Portions(readings, check.Rule, r);
                }
                readings.BringIntoView();
            };
            grid.Children.Add(cell);
        }
        Details.Children.Add(grid);
        Details.Children.Add(Text($"✓ Within target     ! {check.Condition}     ? Incomplete     – No food", color: "MutedText"));
        Details.Children.Add(Text(check.Scale, color: "MutedText"));
        Details.Children.Add(readings);
        if (check.Gap != null) Details.Children.Add(Text(check.Gap));
        if (check.Meal != null) Details.Children.Add(Text(check.Meal.Summary));
        if (check.WeekSplit != null) Details.Children.Add(Text(check.WeekSplit, true));
        if (check.Foods.Length == 0) return;
        Details.Children.Add(new Separator { Margin = new Thickness(0, 9, 0, 7) });
        Details.Children.Add(Text("Recurring foods", true));
        Details.Children.Add(Text($"Complete days {check.Condition} · At least two days in each group."));
        var foods = new ComboBox { ItemsSource = check.Foods.Select(f => f.Name).ToArray(), Margin = new Thickness(0, 3, 0, 5) };
        var counts = Text("", true);
        var dates = Text("", color: "MutedText");
        AutomationProperties.SetName(foods, "Compare a recurring food");
        foods.SelectionChanged += (_, _) =>
        {
            if (foods.SelectedIndex < 0) return;
            var f = check.Foods[foods.SelectedIndex];
            counts.Text = f.Summary;
            dates.Text = "Logged on " + string.Join(", ", f.Dates.Select(d => d.ToString("MMM d")));
        };
        foods.SelectedIndex = 0;
        Details.Children.Add(foods);
        Details.Children.Add(counts);
        Details.Children.Add(dates);
        Details.Children.Add(Text(AdvisorInsights.Meaning, color: "MutedText"));
    }

    private Button OpenDay(DateOnly date) => Link($"Open diary · {date:MMM d}", () => { OpenDate = date; Close(); });

    private Button Correction(long id, ReviewRule rule) => Link($"Review {rule.Field.Name.ToLowerInvariant()}", () =>
        Change(() => new NutrientCorrectionWindow(this, store.TargetDatabase, id, rule.Field.Name).ShowDialog()));

    private void Portions(StackPanel panel, ReviewRule rule, ReviewReading reading)
    {
        foreach (var f in reading.Foods.OrderBy(f => f.Value(rule).HasValue).ThenByDescending(f => f.Value(rule)))
        {
            var amount = f.Value(rule);
            panel.Children.Add(Text($"{f.Food.Name} · {(amount == null ? "Missing" : reading.Balance.Amount(amount))}"));
            panel.Children.Add(Text(f.Caption, color: "MutedText"));
            if (!amount.HasValue && !f.Planned) panel.Children.Add(Correction(f.Food.Id, rule));
        }
    }

    private void ShowGaps()
    {
        var gaps = report.Gaps;
        if (gaps.Length == 0)
        {
            Items.Children.Add(Text(report.LoggedDays == 0 ? "No food logged" : "No missing amounts", true));
            Details.Children.Add(Text("This view checks logged portions for the nutrients in your current settings."));
            return;
        }
        if (gapStart >= gaps.Length) gapStart = 0;
        var visible = gaps.Skip(gapStart).Take(20).ToArray();
        var gap = visible.FirstOrDefault(g => g.Name == food) ?? visible[0];
        food = gap.Name;
        foreach (var g in visible) Option(g.Name, g.Fields, g.Summary, g == gap, () => food = g.Name);
        if (gaps.Length > 20)
        {
            var pages = new WrapPanel();
            void Page(int start) { gapStart = start; Render(); Sidebar.ScrollToTop(); }
            if (gapStart > 0) pages.Children.Add(Link("Previous", () => Page(gapStart - 20)));
            if (gapStart + 20 < gaps.Length) pages.Children.Add(Link("Next", () => Page(gapStart + 20)));
            Items.Children.Add(pages);
        }
        Details.Children.Add(Text(gap.Name, true));
        Details.Children.Add(Text("Enter an amount only if you can verify it for this portion. Each entry can be reviewed separately.", color: "MutedText"));
        foreach (var p in gap.Portions)
        {
            Details.Children.Add(Text($"{p.Date:ddd, MMM d} · {p.Meal}", true));
            var links = new WrapPanel();
            foreach (var rule in p.Rules) links.Children.Add(Correction(p.Id, rule));
            links.Children.Add(OpenDay(p.Date));
            Details.Children.Add(links);
        }
    }

    private void ShowPlans()
    {
        if (report.Outlook.Length == 0)
        {
            Items.Children.Add(Text("No meals planned", true));
            Details.Children.Add(Text("Draft meals for these dates to preview their totals here."));
            Details.Children.Add(OpenPlan(end));
            return;
        }
        var day = report.Outlook.FirstOrDefault(p => p.Day == planFocus) ?? report.Outlook[0];
        planFocus = day.Day;
        foreach (var d in report.Outlook)
            Option($"{d.Day:ddd, MMM d}", d.Summary, $"{d.Planned} planned portion{(d.Planned == 1 ? "" : "s")}",
                day == d, () => planFocus = d.Day);
        Details.Children.Add(Text($"{day.Day:dddd, MMM d} · Projected checks", true));
        Details.Children.Add(OpenPlan(day.Day));
        if (day.Checks.Length == 0) Details.Children.Add(Text("Add a daily target or Advisor limit to compare amounts."));
        foreach (var c in day.Checks)
        {
            Details.Children.Add(new Separator { Margin = new Thickness(0, 7, 0, 7) });
            Details.Children.Add(Text($"{c.Title} · {c.Rule.Reference}", true));
            Details.Children.Add(Text(c.Change, color: c.After.Over ? "DangerText" : null));
            Details.Children.Add(Text(c.Amounts, color: "MutedText"));
            var details = new Expander { Header = "Review portions", Margin = new Thickness(0, 4, 0, 2) };
            details.Expanded += (_, _) =>
            {
                if (details.Content != null) return;
                var panel = new StackPanel { Margin = new Thickness(14, 2, 0, 3) };
                Portions(panel, c.Rule, c.After);
                details.Content = panel;
            };
            Details.Children.Add(details);
        }
    }

    private Button OpenPlan(DateOnly day) => Link($"Open meal planner · {day:MMM d}", () => { PlanDate = day; Close(); });

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        var summary = report.Summary();
        Details.Children.Clear();
        DetailScroll.ScrollToTop();
        Details.Children.Add(Text("Summary preview", true));
        Details.Children.Add(Text("Includes targets and totals. Food names, notes and plans are left out. Only copy if you want these details on your clipboard.", color: "MutedText"));
        var actions = new WrapPanel();
        actions.Children.Add(Link("Copy summary", () =>
        {
            try { Clipboard.SetText(summary); Status.Text = "Copied to clipboard."; }
            catch (ExternalException) { Status.Text = "Clipboard unavailable. Please retry."; }
        }));
        actions.Children.Add(Link("Back to review", Render));
        Details.Children.Add(actions);
        Details.Children.Add(Text(summary));
    }

    private void Targets_Click(object sender, RoutedEventArgs e) =>
        Change(() => new ReportSettingsWindow(this, store.TargetDatabase).ShowDialog());

    private void Checks_Click(object sender, RoutedEventArgs e) => Change(() => editChecks(this));

    private void Change(Action edit)
    {
        try
        {
            edit();
            Reload();
            Controls.IsEnabled = true;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException)
        {
            Status.Text = "Couldn’t refresh insights. Reopen the review to try again.";
            Items.Children.Clear();
            Details.Children.Clear();
            Preview.IsEnabled = Controls.IsEnabled = false;
        }
    }
}
