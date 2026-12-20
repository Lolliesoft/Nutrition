using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed record NutritionLocation(DateOnly Anchor, MonthWindow? Custom, int Mode, string? Nutrient,
    bool Comparison, double Offset);

internal partial class TargetPlannerWindow
{
    private MonthWindow? customWindow;
    private int reportMode;
    private string? gapName;
    private bool comparison, bindingReport;
    internal NutritionLocation? ReturnTo { get; private set; }

    internal void ResumeReport(NutritionLocation location)
    {
        restoreMode = false;
        customWindow = location.Custom;
        reportMode = location.Mode;
        gapName = location.Nutrient;
        comparison = location.Comparison;
        monthly = null;
        MonthTab.IsSelected = true;
        MonthlyScroll.ScrollToVerticalOffset(location.Offset);
    }

    private void OpenRanges_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var range = new NutritionDatesWindow(this, monthly?.Window ?? MonthWindow.For(Selection.Date, Today));
        if (range.ShowDialog() != true) return;
        customWindow = range.Choice;
        goalPage = -1;
        monthly = null;
        RefreshReport();
        ShowStatus(customWindow == null ? "Calendar month restored." :
            "Comparing two periods. Select a calendar date to return to month view.");
    });

    private void ReportMode_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        goalPage = -1;
        reportMode = ReportTabs.Children.IndexOf((Button)sender);
        RenderReport();
    });

    private void RefreshReport()
    {
        ExportPdf.Content = MonthTab.IsSelected ? (customWindow.HasValue ? "Save comparison _PDF…" : "Save monthly _PDF…") : "Save _PDF…";
        ExportPdf.ToolTip = MonthTab.IsSelected ? "Save a summary PDF with coverage and goals, without individual food names" :
            "Export this week's results and the selected trend chart";
        if (!MonthTab.IsSelected || monthly != null) return;
        MonthlyTables.Children.Clear();
        GapOptions.Visibility = Visibility.Collapsed;
        MonthlyHeading.Text = PriorPeriod.Text = "";
        reportSettings = new ReportStorage(database).Read();
        if (restoreMode)
        {
            reportMode = reportSettings.View;
            gapName = reportSettings.Measure >= 0 ? NutritionField.Food[reportSettings.Measure].Name : null;
            restoreMode = false;
        }
        monthly = WindowsTargetCalendar.NutritionReport(database, customWindow ?? MonthWindow.For(Selection.Date, Today));
        MonthlyHeading.Text = monthly.Window.Period;
        PriorPeriod.Text = monthly.Window.Against;
        RenderReport();
    }

    private void RenderReport()
    {
        if (monthly == null) return;
        MonthlyTables.Children.Clear();
        GapNutrient.Visibility = reportMode == 6 ? Visibility.Collapsed : Visibility.Visible;
        GapOptions.Visibility = reportMode is >= 5 and <= 8 ? Visibility.Visible : Visibility.Collapsed;
        foreach (Button tab in ReportTabs.Children)
        {
            bool active = ReportTabs.Children.IndexOf(tab) == reportMode;
            if (active) tab.SetResourceReference(StyleProperty, "Primary");
            else tab.ClearValue(StyleProperty);
            AutomationProperties.SetName(tab, tab.Content + (active ? ", selected" : ""));
        }
        if (reportMode >= 9) ShowGoals(monthly);
        else if (reportMode >= 5) ShowNutrientView(monthly);
        else
        {
            var table = monthly.Tables()[reportMode == 4 ? 0 : reportMode];
            if (reportMode is 0 or 4)
            {
                var fields = (reportMode == 0 ? monthly.Metrics.Take(5) : monthly.Metrics.Skip(5)).ToArray();
                table = table with { Rows = table.Rows.Where(row => fields.Any(m => m.Measure == row[0])).ToArray() };
                Note("Complete days in parentheses. Change is selected minus comparison. Choose a gap count (selected / comparison) to see the foods.");
            }
            else if (reportMode == 3) Note("Select a date to open its diary. Use Back to nutrition report to return.");
            else Note(table.Note);
            if (table.Rows.Length == 0)
                Note(reportMode == 3 ? table.Note : "No foods recorded in either period.");
            else DrawTable(table, monthly);
        }
        int index = NutritionField.Food.FirstOrDefault(f => f.Name == gapName)?.Index ?? -1;
        if (reportSettings.View != reportMode || reportSettings.Measure != index)
        {
            new ReportStorage(database).Remember(reportMode, index);
            reportSettings = reportSettings with { View = reportMode, Measure = index };
        }
        MonthlyScroll.ScrollToTop();
    }

    private void Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13,
            Margin = new Thickness(2, 7, 2, 7) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedText");
        MonthlyTables.Children.Add(note);
    }

    private void DrawTable(ComparisonTable table, NutritionComparison data)
    {
        var days = data.Days.Where(d => d.HasData).ToArray();
        var grid = new Grid();
        foreach (int width in table.Widths) grid.ColumnDefinitions.Add(new() { Width = new GridLength(width, GridUnitType.Star) });
        foreach (var row in table.Rows.Prepend(table.Headers))
        {
            int i = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var background = new Border();
            background.SetResourceReference(Border.BackgroundProperty, i == 0 ? "HeadingBackground" :
                i % 2 == 1 ? "AlternateSurface" : "Surface");
            Grid.SetRow(background, i);
            Grid.SetColumnSpan(background, row.Length);
            grid.Children.Add(background);
            for (int j = 0; j < row.Length; j++)
            {
                FrameworkElement cell;
                if (i > 0 && reportMode == 3 && j == 0) cell = DateLink(days[i-1].Date, row[0]);
                else if (i > 0 && reportMode is 0 or 4 && j == row.Length - 1 &&
                    data.Metrics.FirstOrDefault(m => m.Measure == row[0]) is { HasGaps: true } field)
                {
                    var link = Link(row[j], $"{field.Name}. {field.GapSummary}. Show foods");
                    link.Click += (_, _) =>
                    {
                        reportMode = 5;
                        gapName = field.Name;
                        comparison = field.MissingDays == 0;
                        RenderReport();
                    };
                    cell = link;
                }
                else
                {
                    var label = new TextBlock { Text = row[j], TextWrapping = TextWrapping.Wrap, FontSize = 13,
                        FontWeight = i == 0 || j == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                        Margin = new Thickness(4, 7, 4, 7), TextAlignment = j == 0 ? TextAlignment.Left : TextAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center };
                    label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                    if (i != 0) AutomationProperties.SetName(label, $"{row[0]}, {table.Headers[j]}, {row[j]}");
                    cell = label;
                }
                Grid.SetColumn(cell, j);
                Grid.SetRow(cell, i);
                grid.Children.Add(cell);
            }
        }
        MonthlyTables.Children.Add(grid);
        if (reportMode == 3) Note(table.Note);
    }

    private static Button Link(string text, string hint)
    {
        var button = new Button { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
                FontSize = 13, FontWeight = FontWeights.SemiBold }, ToolTip = hint,
            MinWidth = 0, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(2) };
        button.SetResourceReference(ForegroundProperty, "Accent");
        AutomationProperties.SetName(button, hint);
        return button;
    }

    private Button DateLink(DateOnly date, string caption)
    {
        var button = Link(caption, $"Open diary for {date:D}");
        button.Click += (_, _) =>
        {
            ReturnTo = new(Selection.Date, customWindow, reportMode, gapName, comparison, MonthlyScroll.VerticalOffset);
            DiaryDate = date;
            DialogResult = true;
        };
        return button;
    }

    private void GapChoice(object sender, SelectionChangedEventArgs e)
    {
        if (bindingReport || monthly == null || reportMode < 5 || GapNutrient.SelectedItem is not NutritionComparisonRow row) return;
        gapName = row.Name;
        comparison = GapRange.SelectedIndex == 1;
        RenderReport();
    }

    private void ShowNutrientView(NutritionComparison data)
    {
        var fields = data.Metrics.Where(m => m.Name != "Water").ToArray();
        var field = fields.FirstOrDefault(m => m.Name == gapName) ?? fields.FirstOrDefault(m => m.HasGaps) ?? fields[0];
        if (reportMode == 5 && gapName == null) comparison = field.MissingDays == 0 && field.ComparisonMissingDays > 0;
        gapName = field.Name;
        bindingReport = true;
        try
        {
            GapNutrient.ItemsSource = fields;
            GapNutrient.SelectedItem = field;
            GapRange.ItemsSource = reportMode != 5 ? new[] { "Selected", "Comparison" } : new[] { $"Selected ({field.MissingDays})", $"Comparison ({field.ComparisonMissingDays})" };
            GapRange.SelectedIndex = comparison ? 1 : 0;
        }
        finally { bindingReport = false; }
        var dates = comparison ? data.ComparisonDays : data.Days;
        var nutrient = NutritionField.Food.Single(f => f.Name == field.Name);
        if (reportMode != 5) { ShowInsights(dates, nutrient); return; }
        var days = data.GapDays(field.Name, comparison).ToArray();
        if (days.Length == 0)
        {
            Note((comparison ? data.ComparisonDays : data.Days).Any(day => day.Logged != null)
                ? "Every logged food reports this value." : "No foods logged in these dates.");
            return;
        }
        Note($"These foods lack a {field.Name.ToLowerInvariant()} value. Each listed day is excluded from this nutrient’s average. Select a date to inspect its diary.");
        var common = NutrientInsights.For(dates, nutrient).FrequentGaps.Where(g => g.Entries > 1).Take(3);
        foreach (var gap in common) Note($"Repeated gap · {gap.Name} · {gap.Entries} portions");
        foreach (var day in days)
        {
            var panel = new StackPanel { Margin = new Thickness(7) };
            var link = DateLink(day.Date, day.Date.ToString("ddd, MMM d, yyyy") + "  ›");
            link.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(link);
            foreach (var gap in day.Gaps.Where(f => f.Lacks(field.Name)))
            {
                var line = new DockPanel();
                if (gap.EntryId > 0)
                {
                    var correct = Link("Add " + field.Name, $"Correct {field.Name} for {gap.Name}");
                    DockPanel.SetDock(correct, Dock.Right);
                    correct.Click += (_, _) => Correct(gap.EntryId, field.Name);
                    line.Children.Add(correct);
                }
                line.Children.Add(new TextBlock { Text = $"{gap.Meal}  ·  {gap.Name}", TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(6, 3, 6, 3), VerticalAlignment = VerticalAlignment.Center });
                panel.Children.Add(line);
            }
            var group = new Border { Child = panel, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 6) };
            group.SetResourceReference(Border.BackgroundProperty, "AlternateSurface");
            MonthlyTables.Children.Add(group);
        }
    }
}
