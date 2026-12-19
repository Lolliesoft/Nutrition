using Android.Text;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using PdfDocument = Android.Graphics.Pdf.PdfDocument;
using static CalorieContext.Mobile.AndroidPdfText;

namespace CalorieContext.Mobile;

internal static class WeeklyReportPdf
{
    private const int PageWidth = 612;
    private const int PageHeight = 792;
    private const int Margin = 42;
    private const int ContentWidth = PageWidth - 2 * Margin;
    private const int ContentBottom = 730;
    private const int TableHeaderHeight = 22;
    private static readonly int[] NutritionColumns = [228, 150, 150];
    private static readonly int[] CheckInColumns = [228, 300];

    internal static void Write(WeeklyReport report, bool includeWater, bool includeWeight,
        bool includeHealth, ActivityReportRow[] activity, string? source, Stream output)
    {
        var plum = AColor.Rgb(66, 34, 69);
        var ink = AColor.Rgb(36, 30, 38);
        var muted = AColor.Rgb(87, 76, 90);
        using var document = new PdfDocument();
        using var title = Text(24, plum, bold: true);
        using var caption = Text(11, muted);
        using var heading = Text(15, plum, bold: true);
        using var column = Text(10, AColor.White, bold: true);
        using var body = Text(11, ink);
        using var strong = Text(11, ink, bold: true);
        using var brush = new APaint();
        PdfDocument.Page? page = null;
        int number = 0;
        int top = 0;

        try
        {
            StartPage();
            DrawTable("Daily averages", WeeklyReport.CoverageDescription, ["Nutrient", "Average", "Complete days"],
                NutritionColumns, report.Nutrients.Select(row => new[] { row.Name, row.Value, row.Coverage }).ToArray());
            DrawTable("Week over week", string.Join("\n", new[] { report.TargetSummary, report.ComparisonSummary }.OfType<string>()),
                ["Daily average", "Previous", "Change", "Days"], [184, 130, 132, 82],
                report.Changes.Select(row => new[] { row.Name, row.PreviousValue, row.Change, row.Coverage }).ToArray());
            if (includeHealth && report.Health.Length > 0)
                DrawTable("Health & activity logs", WeeklyReport.HealthDescription,
                    ["Daily average", "Previous", "Selected", "Days"], [170, 145, 145, 68],
                    report.Health.Select(r => new[] { r.Name, r.Previous, r.Current, r.Coverage }).ToArray());
            if (activity.Length > 0)
                DrawTable("Activity, sleep & heart rate", $"{source}\nGoal counts use days with both a reading and a target for that date. Sleep uses the wake date.",
                    ["Measurement", "Previous", "Selected", "Selected goals"], [132, 123, 123, 150],
                    activity.Select(r => new[] { r.Name, r.Previous, $"{r.Value} · {r.Coverage}", r.Goal }).ToArray());
            if (includeWater)
                DrawTable("Water", report.WaterSummary, ["Date", "Water logged"], CheckInColumns,
                    report.Water.Select(row => new[] { row.Date, row.Value }).ToArray());
            if (includeWeight)
                DrawTable("Weight", string.Join("\n", new[] { report.WeightSummary, report.WeightTarget, report.WeightGoalProgress }
                    .OfType<string>()), ["Date", "Weight check-in"], CheckInColumns,
                    report.Weights.Select(row => new[] { row.Date, row.Value }).ToArray());
            FinishPage();
            document.WriteTo(output);
        }
        finally
        {
            FinishPage();
            document.Close();
        }

        ACanvas Canvas() => page?.Canvas ?? throw new InvalidOperationException("The PDF page is unavailable.");

        void FinishPage()
        {
            if (page is { } finished)
            {
                page = null;
                document.FinishPage(finished);
            }
        }

        void StartPage()
        {
            FinishPage();
            using var builder = new PdfDocument.PageInfo.Builder(PageWidth, PageHeight, ++number);
            using var info = builder.Create();
            page = document.StartPage(info);
            var canvas = Canvas();
            canvas.DrawColor(AColor.White);
            canvas.DrawText("Weekly health review", Margin, 58, title);
            canvas.DrawText(report.DateRange, Margin, 80, caption);
            canvas.DrawText(report.FoodSummary, Margin, 98, caption);
            brush.Color = AColor.Rgb(221, 210, 223);
            canvas.DrawLine(Margin, 111, PageWidth - Margin, 111, brush);
            string footer = $"Page {number}";
            canvas.DrawText(footer, PageWidth - Margin - caption.MeasureText(footer), 760, caption);
            top = 123;
        }

        void DrawTable(string name, string description, string[] labels, int[] widths, string[][] rows)
        {
            using var summary = Layout(description, ContentWidth, caption);
            int introHeight = 22 + summary.Height + 8;
            if (rows.Length == 0)
            {
                if (top + introHeight > ContentBottom)
                    StartPage();
                DrawIntro(includeSummary: true);
            }

            for (int index = 0; index < rows.Length; index++)
            {
                var cells = new List<StaticLayout>(widths.Length);
                try
                {
                    for (int i = 0; i < widths.Length; i++)
                        cells.Add(Layout(rows[index][i], widths[i] - 14, i == 1 ? strong : body));
                    int height = cells.Max(cell => cell.Height) + 10;
                    if (index == 0)
                    {
                        if (top + introHeight + TableHeaderHeight + height > ContentBottom)
                            StartPage();
                        DrawIntro(includeSummary: true);
                    }
                    else if (top + height > ContentBottom)
                    {
                        StartPage();
                        DrawIntro(includeSummary: false);
                    }

                    if (index % 2 == 0)
                    {
                        brush.Color = AColor.Rgb(246, 242, 246);
                        Canvas().DrawRect(Margin, top, PageWidth - Margin, top + height, brush);
                    }
                    int x = Margin;
                    for (int i = 0; i < cells.Count; i++)
                    {
                        Draw(cells[i], x + 7, top + 5);
                        x += widths[i];
                    }
                    top += height;
                }
                finally
                {
                    foreach (var cell in cells)
                        cell.Dispose();
                }
            }
            top += 15;

            void DrawIntro(bool includeSummary)
            {
                Canvas().DrawText(name, Margin, top + 15, heading);
                top += 22;
                if (includeSummary)
                {
                    Draw(summary, Margin, top);
                    top += summary.Height + 8;
                }
                if (rows.Length == 0)
                    return;
                brush.Color = plum;
                Canvas().DrawRect(Margin, top, PageWidth - Margin, top + TableHeaderHeight, brush);
                int x = Margin;
                for (int i = 0; i < labels.Length; i++)
                {
                    Canvas().DrawText(labels[i], x + 7, top + 15, column);
                    x += widths[i];
                }
                top += TableHeaderHeight;
            }
        }

        void Draw(StaticLayout layout, int x, int y)
        {
            var canvas = Canvas();
            canvas.Save();
            canvas.Translate(x, y);
            layout.Draw(canvas);
            canvas.Restore();
        }
    }
}
