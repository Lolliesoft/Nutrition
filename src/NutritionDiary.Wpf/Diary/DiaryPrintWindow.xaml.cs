using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal partial class DiaryPrintWindow : Window
{
    readonly Store store;
    readonly DateOnly selectedDate;
    readonly DiaryLayout layout;
    readonly List<(CheckBox CheckBox, DiaryNutrient Nutrient)> columnChoices = [];
    DiaryPrintDocument? document;
    DiaryPrintOptions? printOptions;
    ReportRange? loadedRange;
    IReadOnlyList<DiaryPrintDay> days = [];
    bool initialized;
    int currentPage;

    public DiaryPrintWindow(Window owner, Store store, DateTime selectedDate, DiaryLayout layout)
    {
        this.store = store;
        this.selectedDate = DateOnly.FromDateTime(selectedDate);
        this.layout = layout;
        InitializeComponent();
        Owner = owner;
        SelectedDay.Content = $"Selected day ({selectedDate:d})";
        SelectedDay.IsChecked = true;
        StartDate.SelectedDate = EndDate.SelectedDate = selectedDate.Date;
        OrientationBox.SelectedIndex = PaperBox.SelectedIndex = 0;
        foreach (var column in layout.Columns)
        {
            var nutrient = column.Nutrient;
            var box = new CheckBox { Content = nutrient.Name, IsChecked = column.Visible, Margin = new Thickness(0, 3, 3, 3) };
            box.ToolTip = nutrient.Label;
            box.Checked += Option_Changed;
            box.Unchecked += Option_Changed;
            ColumnOptions.Children.Add(box);
            columnChoices.Add((box, nutrient));
        }
        initialized = true;
        RebuildPreview();
    }

    void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (initialized) RebuildPreview();
    }

    void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        ClearPreview("Enter a valid date for the print range.");
    }

    void RebuildPreview()
    {
        ActionStatus.Text = "";
        bool rangeSelected = SeveralDays.IsChecked == true;
        RangeFields.Visibility = rangeSelected ? Visibility.Visible : Visibility.Collapsed;
        var range = new ReportRange(selectedDate, selectedDate);
        if (rangeSelected)
        {
            if (StartDate.SelectedDate is not DateTime start || EndDate.SelectedDate is not DateTime end || start.Date > end.Date)
            {
                ClearPreview("Choose a starting date on or before the ending date.");
                return;
            }
            range = new ReportRange(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end));
        }

        try
        {
            if (loadedRange != range)
            {
                days = store.ReadDiaryForPrint(range);
                loadedRange = range;
            }
            var columns = columnChoices.Where(choice => choice.CheckBox.IsChecked == true)
                .Select(choice => choice.Nutrient).ToArray();
            printOptions = new DiaryPrintOptions(range, columns, layout.Snacks, SummaryOnly.IsChecked == true,
                SkipEmpty.IsChecked == true, PrintExercise.IsChecked == true, PrintWater.IsChecked == true,
                OrientationBox.SelectedIndex == 1, PaperBox.SelectedIndex == 1);
            document = new DiaryPrintDocument(printOptions, days);
            if (document.PageCount == 0)
            {
                ClearPreview("No days in this range have data for the selected options.");
                return;
            }
            ShowPage(0);
        }
        catch (Exception ex)
        {
            ClearPreview($"Could not prepare the diary. {ex.Message}");
        }
    }

    void ClearPreview(string message)
    {
        document = null;
        PaperView.Child = null;
        PaperFrame.Visibility = Visibility.Collapsed;
        PreviewMessage.Text = message;
        PreviewMessage.Visibility = Visibility.Visible;
        PrintButton.IsEnabled = SavePdfButton.IsEnabled = PreviousPage.IsEnabled = NextPage.IsEnabled =
            PageNumber.IsEnabled = ActualSize.IsEnabled = false;
        PageNumber.Text = "";
        PageCountLabel.Text = "";
    }

    void ShowPage(int page)
    {
        if (document == null) return;
        currentPage = Math.Clamp(page, 0, document.PageCount - 1);
        PaperView.Child = (UIElement)document.GetPage(currentPage).Visual;
        PaperFrame.Visibility = Visibility.Visible;
        PreviewMessage.Visibility = Visibility.Collapsed;
        PrintButton.IsEnabled = SavePdfButton.IsEnabled = PageNumber.IsEnabled = ActualSize.IsEnabled = true;
        PreviousPage.IsEnabled = currentPage > 0;
        NextPage.IsEnabled = currentPage < document.PageCount - 1;
        UpdatePageNumber();
        PageCountLabel.Text = $"of {document.PageCount:N0}";
        PreviewScroll.ScrollToTop();
        FitPage();
    }

    void UpdatePageNumber() => PageNumber.Text = document == null ? "" : (currentPage + 1).ToString(CultureInfo.CurrentCulture);
    void TurnPage_Click(object sender, RoutedEventArgs e) => ShowPage(currentPage + (sender == NextPage ? 1 : -1));

    void PageNumber_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (int.TryParse(PageNumber.Text, out int page) && page >= 1) ShowPage(page - 1);
        else UpdatePageNumber();
        e.Handled = true;
    }

    void PageNumber_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => UpdatePageNumber();
    void Zoom_Changed(object sender, RoutedEventArgs e) => FitPage();
    void Preview_SizeChanged(object sender, SizeChangedEventArgs e) => FitPage();

    void FitPage()
    {
        if (document == null) return;
        var size = document.PageSize;
        double scale = ActualSize.IsChecked == true ? 1 : Math.Max(0.05,
            Math.Min((PreviewStage.ActualWidth - 40) / size.Width, (PreviewStage.ActualHeight - 40) / size.Height));
        PaperView.Width = size.Width * scale;
        PaperView.Height = size.Height * scale;
    }

    void Print_Click(object sender, RoutedEventArgs e)
    {
        if (document == null || printOptions == null) return;
        RunOutput(() =>
        {
            var dialog = new PrintDialog();
            if (dialog.PrintTicket is { } defaultTicket) printOptions.Apply(defaultTicket);
            if (dialog.ShowDialog() != true) return;
            var ticket = dialog.PrintTicket ?? new System.Printing.PrintTicket();
            printOptions.Apply(ticket);
            dialog.PrintTicket = ticket;
            dialog.PrintDocument(document, "CalorieContext food diary");
            ActionStatus.Text = "Diary sent to the printer.";
        });
    }

    void SavePdf_Click(object sender, RoutedEventArgs e)
    {
        if (document == null || printOptions == null) return;
        var dialog = new SaveFileDialog
        {
            Filter = "PDF file (*.pdf)|*.pdf", DefaultExt = ".pdf",
            FileName = $"CalorieContext-diary-{ReportRange.Key(printOptions.Range.Start)}.pdf"
        };
        if (dialog.ShowDialog(this) != true) return;
        RunOutput(() =>
        {
            ReportExport.SaveDocumentPdf(document, dialog.FileName);
            ActionStatus.Text = "Diary PDF saved.";
        });
    }

    void RunOutput(Action output)
    {
        ActionStatus.Text = "";
        try { output(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "CalorieContext print diary", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
