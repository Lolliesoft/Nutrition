using Android.Text;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using PdfDocument = Android.Graphics.Pdf.PdfDocument;
using static CalorieContext.Mobile.AndroidPdfText;

namespace CalorieContext.Mobile;

internal static class VisitReportPdf
{
    private const int Margin = 36, Width = 540, Bottom = 735;
    private static readonly int[] Columns = [150, 171, 219];
    private static readonly string[] Headings = ["Date or measure", "Recorded value", "Details"];

    internal static void Write(VisitReport report, Stream output)
    {
        var plum = AColor.Rgb(74, 31, 66);
        var ink = AColor.Rgb(36, 30, 38);
        var muted = AColor.Rgb(85, 74, 87);
        using var document = new PdfDocument();
        using var title = Text(22, plum, bold: true);
        using var caption = Text(10, muted);
        using var heading = Text(14, plum, bold: true);
        using var column = Text(10, AColor.White, bold: true);
        using var body = Text(10, ink);
        using var strong = Text(10, ink, bold: true);
        using var brush = new APaint();
        using var person = Layout(report.Person, Width, strong);
        PdfDocument.Page? page = null;
        int pageNumber = 0;
        int y = 0;

        try
        {
            foreach (var section in report.Sections)
            {
                using var info = Layout(section.Explanation, Width, caption);
                int firstRow = 0;
                for (int rowIndex = 0; rowIndex < section.Rows.Length; rowIndex++)
                {
                    var row = section.Rows[rowIndex];
                    using var label = Layout(row.Label, Columns[0] - 16, body);
                    using var value = Layout(row.Value, Columns[1] - 16, strong);
                    using var details = Layout(row.Detail, Columns[2] - 16, body);
                    StaticLayout[] cells = [label, value, details];
                    int height = cells.Max(c => c.Height) + 10;
                    if (rowIndex == 0)
                    {
                        if (page == null || y + 65 + info.Height + height > Bottom)
                            StartPage();
                        else y += 14;
                        Section(section.Name, info);
                        firstRow = y;
                    }
                    if (y > firstRow && y + height > Bottom)
                        ContinueSection();

                    // Split unusually long notes on actual line boundaries, independently in each column.
                    int[] lines = [0, 0, 0];
                    while (true)
                    {
                        int[] next = new int[cells.Length];
                        int used = 0;
                        bool more = false;
                        for (int i = 0; i < cells.Length; i++)
                        {
                            var cell = cells[i];
                            int start = cell.GetLineTop(lines[i]);
                            int end = lines[i];
                            while (end < cell.LineCount && y + 10 + cell.GetLineTop(end + 1) - start <= Bottom) end++;
                            if (end == lines[i] && end < cell.LineCount)
                                throw new InvalidDataException("A line exceeds the report page height.");
                            next[i] = end;
                            more |= end < cell.LineCount;
                            used = Math.Max(used, cell.GetLineTop(end) - start);
                        }
                        if (rowIndex % 2 == 0)
                        {
                            brush.Color = AColor.Rgb(246, 243, 246);
                            Canvas().DrawRect(Margin, y, Margin + Width, y + used + 10, brush);
                        }
                        int x = Margin;
                        for (int i = 0; i < cells.Length; i++)
                        {
                            if (next[i] > lines[i])
                                Draw(cells[i], x + 8, y + 5, cells[i].GetLineTop(lines[i]), cells[i].GetLineTop(next[i]));
                            x += Columns[i];
                        }
                        y += used + 10;
                        if (!more) break;
                        lines = next;
                        ContinueSection();
                    }
                }

                void ContinueSection()
                {
                    StartPage();
                    Section(section.Name + " (continued)", info);
                    firstRow = y;
                }
            }
            FinishPage();
            document.WriteTo(output);
        }
        finally
        {
            FinishPage();
            document.Close();
        }

        ACanvas Canvas() => page?.Canvas ?? throw new InvalidOperationException("The PDF page is unavailable.");

        void Draw(StaticLayout layout, int x, int top, int start, int end)
        {
            var canvas = Canvas();
            canvas.Save();
            canvas.Translate(x, top - start);
            canvas.ClipRect(0, start, layout.Width, end);
            layout.Draw(canvas);
            canvas.Restore();
        }

        void FinishPage()
        {
            if (page is not { } finished) return;
            page = null;
            document.FinishPage(finished);
        }

        void StartPage()
        {
            FinishPage();
            using var builder = new PdfDocument.PageInfo.Builder(612, 792, ++pageNumber);
            using var info = builder.Create();
            page = document.StartPage(info);
            var canvas = Canvas();
            canvas.DrawColor(AColor.White);
            canvas.DrawText("Health report", Margin, 52, title);
            canvas.DrawText(report.Dates, Margin + Width - caption.MeasureText(report.Dates), 51, caption);
            y = 64;
            if (report.Person.Length > 0)
            {
                Draw(person, Margin, y, 0, person.Height);
                y += person.Height + 8;
            }
            brush.Color = AColor.Rgb(219, 209, 221);
            canvas.DrawLine(Margin, y, Margin + Width, y, brush);
            y += 12;
            canvas.DrawLine(Margin, 746, Margin + Width, 746, brush);
            canvas.DrawText("Personal health record  ·  Saved entries only", Margin, 764, caption);
            string footer = $"Page {pageNumber}";
            canvas.DrawText(footer, Margin + Width - caption.MeasureText(footer), 764, caption);
        }

        void Section(string name, StaticLayout explanation)
        {
            var canvas = Canvas();
            canvas.DrawText(name, Margin, y + 14, heading);
            y += 20;
            Draw(explanation, Margin, y, 0, explanation.Height);
            y += explanation.Height + 7;
            brush.Color = plum;
            canvas.DrawRect(Margin, y, Margin + Width, y + 22, brush);
            int x = Margin;
            for (int i = 0; i < Columns.Length; i++)
            {
                canvas.DrawText(Headings[i], x + 8, y + 15, column);
                x += Columns[i];
            }
            y += 22;
        }
    }
}
