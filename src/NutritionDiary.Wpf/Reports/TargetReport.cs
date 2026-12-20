using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static NutritionDiary.Wpf.CalendarReading;

namespace NutritionDiary.Wpf;

internal static class TargetReport
{
    internal static void SaveMonth(CalorieContext.Core.NutritionComparison report, string path, CalorieContext.Core.PersonalGoal[]? goals = null)
    {
        var plum = new SolidColorBrush(Color.FromRgb(91, 12, 54));
        var light = new SolidColorBrush(Color.FromRgb(247, 241, 244));
        var document = new FlowDocument
        {
            PagePadding = new Thickness(44, 36, 44, 36), ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = Brushes.Black, Background = Brushes.White
        };
        void Heading(string text, int size, bool newPage = false) =>
            document.Blocks.Add(new Paragraph(new Run(text)) { FontSize = size, FontWeight = FontWeights.SemiBold,
                Foreground = plum, Margin = new Thickness(0, 9, 0, 4), KeepWithNext = true, BreakPageBefore = newPage });
        Heading(report.Window.IsCustom ? "Nutrition comparison" : "Monthly nutrition", 25);
        Heading(report.Window.Period + "     ·     " + report.Window.Against, 15);
        var sections = report.Tables();
        // Start the targets together and carry the dates and column headers onto
        // continuation pages. Keep short daily lists on the same page as the targets.
        void WriteTable(CalorieContext.Core.ComparisonTable section, bool newPage)
        {
            Heading(section.Title + (newPage ? $"     ·     {report.Window.Period}" : ""), 17, newPage);
            document.Blocks.Add(new Paragraph(new Run(section.Note))
                { FontSize = 12, Margin = new Thickness(0, 0, 0, 6), KeepWithNext = section.Rows.Length > 0 });
            if (section.Rows.Length == 0) return;
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
            foreach (int width in section.Widths) table.Columns.Add(new TableColumn { Width = new GridLength(718d * width / 528) });
            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            foreach (var row in section.Rows.Prepend(section.Headers))
            {
                int index = group.Rows.Count;
                var cells = new TableRow { Background = index == 0 ? plum : index % 2 == 1 ? light : Brushes.White,
                    Foreground = index == 0 ? Brushes.White : Brushes.Black,
                    FontWeight = index == 0 ? FontWeights.SemiBold : FontWeights.Normal };
                foreach (var value in row)
                    cells.Cells.Add(new TableCell(new Paragraph(new Run(value)) { Margin = new Thickness(0) })
                        { Padding = new Thickness(5, 3, 3, 3) });
                group.Rows.Add(cells);
            }
            document.Blocks.Add(table);
        }
        WriteTable(sections[0], false);
        WriteTable(sections[1], false);
        WriteTable(sections[2], true);
        var detail = sections[3];
        const int firstRows = 21;
        WriteTable(detail with { Rows = detail.Rows.Take(firstRows).ToArray() }, false);
        foreach (var rows in detail.Rows.Skip(firstRows).Chunk(32))
            WriteTable(detail with { Rows = rows, Title = "Daily detail (continued)" }, true);
        if (goals != null)
            foreach (var section in CalorieContext.Core.GoalReview.Printable(report, goals))
                WriteTable(section, true);
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(816, 1056);
        paginator.ComputePageCount();
        ReportExport.SaveDocumentPdf(paginator, path);
    }

    internal static void Save(TargetSnapshot snapshot, int metric, int weeks, string path)
    {
        var week = snapshot.Current;
        var plum = new SolidColorBrush(Color.FromRgb(91, 12, 54));
        var light = new SolidColorBrush(Color.FromRgb(247, 241, 244));
        var ink = new SolidColorBrush(Color.FromRgb(39, 29, 38));
        var document = new FlowDocument
        {
            PagePadding = new Thickness(44, 36, 44, 36), ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Segoe UI"), FontSize = 14, Foreground = ink, Background = Brushes.White
        };
        void Line(string text, int size = 14, bool heading = false)
        {
            document.Blocks.Add(new Paragraph(new Run(text))
            {
                Margin = new Thickness(0, heading ? 12 : 4, 0, 5), FontSize = size, KeepWithNext = heading,
                Foreground = heading ? plum : ink, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
        Line("Weekly targets", 27, true);
        Line(week.Period, 18);
        Line(CalendarWeek.BalanceText(week.Balance), 22, true);
        Line($"Target   {Format(week.Budget)} kcal      Logged   {Format(week.Logged)} kcal      Coverage   {week.LoggedDays}/7 days");
        if (week.HasDrafts) Line($"Planned meals   {Format(week.Planned)} kcal      Projected   {CalendarWeek.BalanceText(week.Projection)}");
        Line("The weekly balance uses logged food before activity adjustments. Only the projection includes drafts.", 12);
        Line("Daily targets and calories", 18, true);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 6), FontSize = 13 };
        foreach (int width in new[] { 108, 76, 76, 76, 72, 66, 60, 184 })
            table.Columns.Add(new TableColumn { Width = new GridLength(width) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        void Row(params string[] cells)
        {
            int index = group.Rows.Count;
            var row = new TableRow { Background = index == 0 ? plum : index % 2 == 1 ? light : Brushes.White,
                Foreground = index == 0 ? Brushes.White : ink, FontWeight = index == 0 ? FontWeights.SemiBold : FontWeights.Normal };
            foreach (var text in cells)
                row.Cells.Add(new TableCell(new Paragraph(new Run(text)) { Margin = new Thickness(0) }) { Padding = new Thickness(6, 5, 2, 5) });
            group.Rows.Add(row);
        }
        Row("Date", "Target", "Logged", "Planned", "Protein", "Carbs", "Fat", "Water logged / goal");
        foreach (var day in week.Days)
        {
            var goals = day.Plan.Effective.Targets;
            Row(day.DayText, day.GoalText, day.LoggedText, day.DraftText, Format(goals.Protein), Format(goals.Carbs), Format(goals.Fat), day.WaterText);
        }
        document.Blocks.Add(table);
        Line("Energy in kcal, macro targets in grams and water in mL. A dash marks missing or incomplete values.", 12);
        Line($"{WindowsTargetCalendar.Metrics[metric]} · days meeting target", 18, true);
        Line("Weeks ending on the dates shown. " + (metric == 0 ? "At or below target." : "At or above target.") +
            " Days without a target or complete values are excluded.", 12);
        var chart = new StackPanel { Width = 718 };
        foreach (var point in snapshot.Weeks.Take(weeks))
        {
            var (met, count) = point.Results(metric);
            var row = new DockPanel { Height = 26, LastChildFill = true };
            var label = new TextBlock { Text = point.End.ToString("MMM d, yyyy"), Width = 130, VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Text = count == 0 ? "—" : $"{met}/{count}", Width = 62,
                TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(label);
            row.Children.Add(value);
            var fill = new Border { Background = plum, HorizontalAlignment = HorizontalAlignment.Left,
                Width = count == 0 ? 0 : 526d * met / count };
            row.Children.Add(new Border { Height = 10, Background = light, Child = fill });
            chart.Children.Add(row);
        }
        document.Blocks.Add(new BlockUIContainer(chart));
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(816, 1056);
        paginator.ComputePageCount();
        ReportExport.SaveDocumentPdf(paginator, path);
    }
}
