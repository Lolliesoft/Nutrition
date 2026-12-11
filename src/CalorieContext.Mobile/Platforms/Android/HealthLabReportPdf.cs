using Android.Text;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using PdfDocument = Android.Graphics.Pdf.PdfDocument;
using static CalorieContext.Mobile.AndroidPdfText;

namespace CalorieContext.Mobile;

internal static class HealthLabReportPdf
{
    private const int PageWidth = 612;
    private const int PageHeight = 792;
    private const int Margin = 42;
    private const int ContentWidth = PageWidth - 2 * Margin;
    private const int ContentBottom = 730;
    private static readonly int[] Columns = [76, 121, 103, 104, 124];
    private static readonly string[] Captions = ["Date", "Test", "Result and unit", "Reference range", "Lab / source"];

    internal static void Write(HealthLabReport report, Stream output)
    {
        var plum = AColor.Rgb(66, 34, 69);
        var ink = AColor.Rgb(36, 30, 38);
        var muted = AColor.Rgb(87, 76, 90);
        using var document = new PdfDocument();
        using var title = Text(24, plum, bold: true);
        using var caption = Text(10, muted);
        using var heading = Text(14, plum, bold: true);
        using var column = Text(10, AColor.White, bold: true);
        using var body = Text(10, ink);
        using var strong = Text(10, ink, bold: true);
        using var brush = new APaint { Color = plum };
        PdfDocument.Page? page = null;
        int pageNumber = 0;
        int top = 0;

        try
        {
            StartPage("Lab results");
            for (int i = 0; i < report.Results.Count; i++)
                DrawResult(report.Results[i], striped: i % 2 == 0);
            if (report.IncludeMedicationChanges)
            {
                top += 14;
                if (top + 50 > ContentBottom)
                    StartPage("Medication changes");
                else
                    Section("Medication changes");
                if (report.Changes.Count == 0)
                    Canvas().DrawText("No changes in this period.", Margin, top + 12, caption);
                foreach (var change in report.Changes)
                    DrawMedication(change);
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

        void FinishPage()
        {
            if (page is { } finished)
            {
                page = null;
                document.FinishPage(finished);
            }
        }

        void StartPage(string section)
        {
            FinishPage();
            using var builder = new PdfDocument.PageInfo.Builder(PageWidth, PageHeight, ++pageNumber);
            using var info = builder.Create();
            page = document.StartPage(info);
            var canvas = Canvas();
            canvas.DrawColor(AColor.White);
            canvas.DrawText("Lab report", Margin, 59, title);
            canvas.DrawText(report.DateRange, Margin, 80, caption);
            brush.Color = AColor.Rgb(221, 210, 223);
            canvas.DrawLine(Margin, 94, PageWidth - Margin, 94, brush);
            string footer = $"Page {pageNumber}";
            canvas.DrawText(footer, PageWidth - Margin - caption.MeasureText(footer), 760, caption);
            top = 109;
            Section(section);
            if (section == "Lab results")
            {
                brush.Color = plum;
                canvas.DrawRect(Margin, top, PageWidth - Margin, top + 23, brush);
                int x = Margin;
                for (int index = 0; index < Columns.Length; index++)
                {
                    canvas.DrawText(Captions[index], x + 6, top + 15, column);
                    x += Columns[index];
                }
                top += 23;
            }
        }

        void Section(string text)
        {
            Canvas().DrawText(text, Margin, top + 12, heading);
            top += 24;
        }

        void DrawResult(HealthLabResult result, bool striped)
        {
            string[] values = [result.Day.ToString("d"), result.Test, result.DisplayValue,
                result.HasReferenceRange ? result.ReferenceRange : "-", result.Source.Length > 0 ? result.Source : "-"];
            var cells = new List<StaticLayout>(Columns.Length);
            try
            {
                for (int index = 0; index < Columns.Length; index++)
                    cells.Add(Layout(values[index].Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '),
                        Columns[index] - 12, index == 1 ? strong : body));
                int height = cells.Max(cell => cell.Height) + 12;
                if (top + height > ContentBottom)
                    StartPage("Lab results");
                if (striped)
                {
                    brush.Color = AColor.Rgb(246, 242, 246);
                    Canvas().DrawRect(Margin, top, PageWidth - Margin, top + height, brush);
                }
                int x = Margin;
                for (int index = 0; index < cells.Count; index++)
                {
                    Draw(cells[index], x + 6, top + 6);
                    x += Columns[index];
                }
                top += height;
            }
            finally
            {
                foreach (var cell in cells)
                    cell.Dispose();
            }
        }

        void DrawMedication(MedicationChange change)
        {
            string label = $"{change.Day:d}   {change.Name}   {MedicationChange.KindLabel(change.Kind)}";
            using var name = Layout(label, ContentWidth, strong);
            if (top + name.Height + 22 > ContentBottom)
                StartPage("Medication changes");
            Draw(name, Margin, top);
            top += name.Height + 4;

            if (change.HasNotes)
            {
                using var notes = Layout(change.Notes, ContentWidth, body);
                for (int first = 0; first < notes.LineCount;)
                {
                    int offset = notes.GetLineTop(first);
                    if (top + notes.GetLineTop(first + 1) - offset > ContentBottom)
                        StartPage("Medication changes");
                    int last = first + 1;
                    while (last < notes.LineCount && top + notes.GetLineTop(last + 1) - offset <= ContentBottom)
                        last++;
                    int height = notes.GetLineTop(last) - offset;
                    var canvas = Canvas();
                    canvas.Save();
                    canvas.ClipRect(Margin, top, PageWidth - Margin, top + height);
                    canvas.Translate(Margin, top - offset);
                    notes.Draw(canvas);
                    canvas.Restore();
                    top += height;
                    first = last;
                }
            }
            top += 10;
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
