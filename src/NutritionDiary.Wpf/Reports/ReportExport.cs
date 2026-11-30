using System.Globalization;
using System.IO;
using System.Printing;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NutritionDiary.Wpf;

internal static class ReportExport
{
    public static void Save(ReportViewData report, string format, string path)
    {
        string staging = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.caloriesoft-report.tmp");
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                switch (format)
                {
                    case "csv": Csv(stream, report.Table()); break;
                    case "png": Encode(stream, Render(report), new PngBitmapEncoder()); break;
                    case "pdf": Pdf(stream, Render(report)); break;
                    default: throw new ArgumentOutOfRangeException(nameof(format));
                }
            }
            File.Move(staging, path, overwrite: true);
        }
        finally { File.Delete(staging); }
    }

    static void Csv(Stream output, ReportTable table)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(true), leaveOpen: true);
        writer.WriteLine(string.Join(",", table.Headers.Select(Quote)));
        foreach (var row in table.Rows)
            writer.WriteLine(string.Join(",", row.Select(value => value switch
            {
                null => "", DateOnly date => ReportRange.Key(date),
                double number => number.ToString("R", CultureInfo.InvariantCulture),
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture), _ => Quote(value.ToString() ?? "")
            })));
        static string Quote(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
    }

    static RenderTargetBitmap Render(ReportViewData report)
    {
        const double width = 1070, dpi = 192;
        var page = new Border
        {
            Width = width, Background = Brushes.White, Padding = new Thickness(26), UseLayoutRounding = true,
            Child = ReportLayout.Create(report, interactive: false)
        };
        page.Resources.MergedDictionaries.Add(AppearancePalette.Create(false, AppearanceSkin.CalorieSoft, false));
        TextElement.SetFontFamily(page, new FontFamily("Segoe UI"));
        page.Measure(new Size(width, double.PositiveInfinity));
        double height = Math.Ceiling(page.DesiredSize.Height);
        page.Arrange(new Rect(0, 0, width, height));
        page.UpdateLayout();
        var image = new RenderTargetBitmap((int)(width * dpi / 96), (int)(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        image.Render(page);
        return image;
    }

    static void Encode(Stream stream, BitmapSource image, BitmapEncoder encoder)
    {
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
    }

    public static bool Print(ReportViewData report)
    {
        var dialog = new PrintDialog();
        if (dialog.PrintTicket is { } ticket) ticket.PageOrientation = PageOrientation.Landscape;
        if (dialog.ShowDialog() != true) return false;
        var image = Render(report);
        var area = Fit(image, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight, 12);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) drawing.DrawImage(image, area);
        dialog.PrintVisual(visual, $"CalorieSoft — {report.Title}");
        return true;
    }

    static Rect Fit(BitmapSource image, double width, double height, double margin)
    {
        double scale = Math.Min((width - 2 * margin) / image.PixelWidth, (height - 2 * margin) / image.PixelHeight);
        double fittedWidth = image.PixelWidth * scale;
        return new Rect((width - fittedWidth) / 2, margin, fittedWidth, image.PixelHeight * scale);
    }

    // A one-page PDF for the same high-resolution report used by PNG and printing.
    static void Pdf(Stream output, BitmapSource image)
    {
        const int width = 792, height = 612;
        using var jpeg = new MemoryStream();
        Encode(jpeg, image, new JpegBitmapEncoder { QualityLevel = 95 });
        var rect = Fit(image, width, height, 24);
        string paint = FormattableString.Invariant($"q\n{rect.Width:0.###} 0 0 {rect.Height:0.###} {rect.X:0.###} {height - rect.Bottom:0.###} cm\n/Report Do\nQ\n");

        void Write(string value) => output.Write(Encoding.ASCII.GetBytes(value));
        var offsets = new long[6];
        void Start(int id)
        {
            offsets[id] = output.Position;
            Write(FormattableString.Invariant($"{id} 0 obj\n"));
        }

        Write("%PDF-1.4\n");
        output.Write(new byte[] { 37, 226, 227, 207, 211, 10 });
        Start(1);
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        Start(2);
        Write("<< /Type /Pages /Count 1 /Kids [3 0 R] >>\nendobj\n");
        Start(3);
        Write(FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /XObject << /Report 4 0 R >> >> /Contents 5 0 R >>\nendobj\n"));
        Start(4);
        Write(FormattableString.Invariant($"<< /Type /XObject /Subtype /Image /Width {image.PixelWidth} /Height {image.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n"));
        jpeg.WriteTo(output);
        Write("\nendstream\nendobj\n");
        Start(5);
        Write(FormattableString.Invariant($"<< /Length {paint.Length} >>\nstream\n{paint}endstream\nendobj\n"));
        long xref = output.Position;
        Write("xref\n0 6\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Length; i++) Write(FormattableString.Invariant($"{offsets[i]:0000000000} 00000 n \n"));
        Write(FormattableString.Invariant($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
    }
}
