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
    public static void Save(ReportViewData report, string format, string path) => SaveFile(path, stream =>
    {
        switch (format)
        {
            case "csv": Csv(stream, report.Table()); break;
            case "png": Encode(stream, Render(report), new PngBitmapEncoder()); break;
            case "pdf":
                var image = Render(report);
                var paper = new Size(792, 612);
                Pdf(stream, 1, paper, _ => (image, Fit(image, paper.Width, paper.Height, 24)));
                break;
            default: throw new ArgumentOutOfRangeException(nameof(format));
        }
    });

    public static void SaveDocumentPdf(DocumentPaginator document, string path)
    {
        const double dpi = 192, pointsPerDip = 72d / 96;
        var size = document.PageSize;
        var paper = new Size(size.Width * pointsPerDip, size.Height * pointsPerDip);
        SaveFile(path, stream => Pdf(stream, document.PageCount, paper, index =>
        {
            using var page = document.GetPage(index);
            var image = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi / 96), (int)Math.Ceiling(size.Height * dpi / 96),
                dpi, dpi, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var drawing = background.RenderOpen()) drawing.DrawRectangle(Brushes.White, null, new Rect(size));
            image.Render(background);
            image.Render(page.Visual);
            return (image, new Rect(paper));
        }));
    }

    internal static void SaveFile(string path, Action<Stream> write)
    {
        string staging = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.caloriecontext-report.tmp");
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(stream);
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
        page.Resources.MergedDictionaries.Add(AppearancePalette.Create(false, AppearanceSkin.CalorieContext, false));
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
        dialog.PrintVisual(visual, $"CalorieContext — {report.Title}");
        return true;
    }

    static Rect Fit(BitmapSource image, double width, double height, double margin)
    {
        double scale = Math.Min((width - 2 * margin) / image.PixelWidth, (height - 2 * margin) / image.PixelHeight);
        double fittedWidth = image.PixelWidth * scale;
        return new Rect((width - fittedWidth) / 2, margin, fittedWidth, image.PixelHeight * scale);
    }

    // Write each page separately so the export only needs one rendered image at a time.
    static void Pdf(Stream output, int pageCount, Size paper, Func<int, (BitmapSource Image, Rect Area)> render)
    {
        void Write(string value) => output.Write(Encoding.ASCII.GetBytes(value));
        var offsets = new long[3 + 3 * pageCount];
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
        Write(FormattableString.Invariant($"<< /Type /Pages /Count {pageCount} /Kids ["));
        for (int i = 0; i < pageCount; i++) Write(FormattableString.Invariant($"{3 + 3 * i} 0 R "));
        Write("] >>\nendobj\n");

        for (int i = 0; i < pageCount; i++)
        {
            int id = 3 + 3 * i;
            var (image, rect) = render(i);
            using var jpeg = new MemoryStream();
            Encode(jpeg, image, new JpegBitmapEncoder { QualityLevel = 95 });
            var paint = FormattableString.Invariant($"q\n{rect.Width:0.###} 0 0 {rect.Height:0.###} {rect.X:0.###} {paper.Height - rect.Bottom:0.###} cm\n/Report Do\nQ\n");

            Start(id);
            Write(FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {paper.Width:0.###} {paper.Height:0.###}] /Resources << /XObject << /Report {id + 1} 0 R >> >> /Contents {id + 2} 0 R >>\nendobj\n"));
            Start(id + 1);
            Write(FormattableString.Invariant($"<< /Type /XObject /Subtype /Image /Width {image.PixelWidth} /Height {image.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n"));
            jpeg.WriteTo(output);
            Write("\nendstream\nendobj\n");
            Start(id + 2);
            Write(FormattableString.Invariant($"<< /Length {paint.Length} >>\nstream\n{paint}endstream\nendobj\n"));
        }
        long xref = output.Position;
        Write(FormattableString.Invariant($"xref\n0 {offsets.Length}\n0000000000 65535 f \n"));
        for (int i = 1; i < offsets.Length; i++) Write(FormattableString.Invariant($"{offsets[i]:0000000000} 00000 n \n"));
        Write(FormattableString.Invariant($"trailer\n<< /Size {offsets.Length} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
    }
}
