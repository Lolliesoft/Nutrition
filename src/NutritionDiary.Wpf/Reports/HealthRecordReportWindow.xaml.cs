using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthRecordReportWindow : Window
{
    private readonly IReadOnlyList<LabResult> results;
    private readonly IReadOnlyList<MedicationChange> medication;
    private readonly ReportRange range;
    internal LabSeriesKey? InitialGraphSeries { get; init; }

    internal HealthRecordReportWindow(Window owner, IReadOnlyList<LabResult> results,
        IReadOnlyList<MedicationChange> medication, ReportRange range)
    {
        this.results = results;
        this.medication = medication;
        this.range = range;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        IncludeMedication.IsEnabled = medication.Count > 0;
        IncludeMedication.Visibility = medication.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReportGraphButton.IsEnabled = results.Count > 0;
        RefreshPreview();
    }

    private void IncludeMedication_Changed(object sender, RoutedEventArgs e) => RefreshPreview();

    private void RefreshPreview() => ReportViewer.Document = CreateDocument(null);

    private void Graph_Click(object sender, RoutedEventArgs e)
    {
        if (results.Count > 0)
            new LabGraphWindow(this, results, IncludeMedication.IsChecked == true ? medication : [], range, InitialGraphSeries).ShowDialog();
    }

    private FlowDocument CreateDocument(Size? paper)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            PagePadding = new Thickness(paper.HasValue ? 36 : 16),
            ColumnWidth = double.PositiveInfinity
        };
        if (paper is Size size)
        {
            document.PageWidth = size.Width;
            document.PageHeight = size.Height;
            document.Foreground = Brushes.Black;
        }
        else document.SetResourceReference(TextElement.ForegroundProperty, "Ink");

        document.Blocks.Add(Heading("Lab results report", 23));
        document.Blocks.Add(new Paragraph(new Run($"{range.Label} · {results.Count:N0} recorded {(results.Count == 1 ? "result" : "results")}"))
        {
            Margin = new Thickness(0, 4, 0, 12)
        });
        var rows = new TableRowGroup();
        rows.Rows.Add(Row(["Date", "Test", "Result", "Unit", "Lab reference range", "Range status", "Lab or source"], heading: true));
        foreach (var result in results)
            rows.Rows.Add(Row([result.Date.ToString("d"), result.Test, result.Result, result.Unit, result.ReferenceRange, result.RangeLabel, result.Source]));
        var table = new Table { CellSpacing = 0 };
        foreach (double width in new[] { .9, 1.3, .85, .65, 1.1, 1.05, 1.15 })
            table.Columns.Add(new TableColumn { Width = new GridLength(width, GridUnitType.Star) });
        table.RowGroups.Add(rows);
        document.Blocks.Add(table);

        if (IncludeMedication.IsChecked == true && medication.Count > 0)
        {
            document.Blocks.Add(Heading("Medication changes", 17));
            foreach (var change in medication)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, 3, 0, 3) };
                paragraph.Inlines.Add(new Bold(new Run(change.Date.ToString("d"))));
                paragraph.Inlines.Add(new Run("  " + change.Note));
                document.Blocks.Add(paragraph);
            }
        }
        return document;
    }

    private static TableRow Row(string[] values, bool heading = false)
    {
        var row = new TableRow();
        foreach (string value in values)
        {
            var cell = new TableCell(new Paragraph(new Run(value)) { Margin = new Thickness(0) })
            {
                Padding = new Thickness(4, 6, 4, 6),
                BorderThickness = new Thickness(0, 0, 0, 0.5)
            };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "BorderLine");
            if (heading) cell.FontWeight = FontWeights.SemiBold;
            row.Cells.Add(cell);
        }
        return row;
    }

    private static Paragraph Heading(string text, int fontSize) => new(new Run(text))
    {
        FontSize = fontSize,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 8, 0, 3),
        KeepWithNext = true
    };

    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PDF file (*.pdf)|*.pdf|Rich Text Format (*.rtf)|*.rtf",
            FileName = $"CalorieContext-lab-results-{ReportRange.Key(range.End)}"
        };
        if (dialog.ShowDialog(this) != true) return;
        if (dialog.FilterIndex == 2)
            Output(() => SaveRichText(dialog.FileName), "Lab report saved.");
        else
            Output(() => ReportExport.SaveDocumentPdf(Paginate(new Size(816, 1056)), dialog.FileName), "Lab report PDF saved.");
    }

    private void SaveRichText(string path)
    {
        var document = CreateDocument(new Size(816, 1056));
        var content = new TextRange(document.ContentStart, document.ContentEnd);
        ReportExport.SaveFile(path, stream => content.Save(stream, DataFormats.Rtf));
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        Output(() => dialog.PrintDocument(Paginate(new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight)),
            "CalorieContext lab results report"), "Lab report sent to the printer.");
    }

    private DocumentPaginator Paginate(Size paper)
    {
        var document = CreateDocument(paper);
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = paper;
        paginator.ComputePageCount();
        return paginator;
    }

    private void Output(Action action, string success)
    {
        ReportStatus.Text = "";
        try
        {
            action();
            ReportStatus.Text = success;
        }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex) || ex is System.Printing.PrintSystemException)
        {
            ReportStatus.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Lab results report", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
