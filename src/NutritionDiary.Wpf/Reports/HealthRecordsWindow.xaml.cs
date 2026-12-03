using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthRecordsWindow : Window
{
    private sealed record TestFilter(LabSeriesKey? Key, string Label);

    private readonly Store store;
    private readonly DateOnly diaryDate;
    private readonly LabResult? initialResult;
    private List<LabResult> results = [];
    private List<MedicationChange> medication = [];
    private LabResult[] visibleResults = [];
    private bool updating;
    private bool attachingDocument;

    internal HealthRecordsWindow(Window owner, Store store, DateOnly diaryDate, LabResult? initialResult = null)
    {
        this.store = store;
        this.diaryDate = diaryDate;
        this.initialResult = initialResult;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
    }

    private void Records_Loaded(object sender, RoutedEventArgs e)
    {
        RunRecordAction(() =>
        {
            LoadMedication();
            LoadDocuments();
            LoadResults(initialResult?.Id, initialResult is null ? null : LabSeriesKey.For(initialResult));
        });
        LabFilter.Focus();
    }

    private void LoadResults(long? selectId = null, LabSeriesKey? filter = null)
    {
        results = store.AllLabResults();
        filter ??= (LabFilter.SelectedItem as TestFilter)?.Key;
        var tests = results.GroupBy(LabSeriesKey.For).Select(group =>
            new TestFilter(group.Key, LabSeriesKey.LabelFor(group.First())))
            .OrderBy(test => test.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        updating = true;
        try
        {
            LabFilter.ItemsSource = new[] { new TestFilter(null, "All tests") }.Concat(tests).ToArray();
            LabFilter.SelectedItem = tests.FirstOrDefault(test => test.Key == filter) ?? LabFilter.Items[0];
        }
        finally { updating = false; }
        UpdateResults(selectId);
    }

    private DateOnly? From => FromDate.SelectedDate is DateTime date ? DateOnly.FromDateTime(date) : null;
    private DateOnly? To => ToDate.SelectedDate is DateTime date ? DateOnly.FromDateTime(date) : null;

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !updating) UpdateResults();
    }

    private void FilterDate_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        LabStatus.Text = sender == FromDate ? "Enter a valid starting date." : "Enter a valid ending date.";
    }

    private void ClearDates_Click(object sender, RoutedEventArgs e)
    {
        updating = true;
        try { FromDate.SelectedDate = ToDate.SelectedDate = null; }
        finally { updating = false; }
        UpdateResults();
        FromDate.Focus();
    }

    private void UpdateResults(long? selectId = null)
    {
        selectId ??= (ResultGrid.SelectedItem as LabResult)?.Id;
        var filter = (LabFilter.SelectedItem as TestFilter)?.Key;
        var from = From;
        var to = To;
        bool valid = from is null || to is null || from.Value <= to.Value;
        ClearDates.IsEnabled = from.HasValue || to.HasValue;
        visibleResults = valid
            ? results.Where(row => (filter is null || LabSeriesKey.For(row) == filter.Value) &&
                (from is null || row.Date >= from) && (to is null || row.Date <= to)).ToArray()
            : [];
        ResultGrid.ItemsSource = visibleResults;
        ResultGrid.SelectedItem = visibleResults.FirstOrDefault(row => row.Id == selectId);
        if (ResultGrid.SelectedItem is { } selected) ResultGrid.ScrollIntoView(selected);
        PreviewReport.IsEnabled = ViewGraph.IsEnabled = visibleResults.Length != 0;

        var trend = filter.HasValue ? LabTrends.Build(visibleResults, from, to, medication) : null;
        PlotBorder.Visibility = trend?.Chart is null ? Visibility.Collapsed : Visibility.Visible;
        LabTrendDisplay.Show(LabChart, LabLegend, trend, visibleResults.FirstOrDefault()?.Test ?? "", ChartHeight);

        LabStatus.Text = !valid ? "Choose a starting date on or before the ending date."
            : results.Count == 0 ? "Add a result or panel to start your lab history."
            : visibleResults.Length == 0 ? "No lab results match these filters."
            : filter is null ? "Choose a test and unit to see its trend."
            : filter.Value.Unit.Length == 0 ? "Choose a reported unit on each result you want to chart."
            : trend?.Chart is null ? "This selection has no plain numeric results to chart."
            : LabTrendDisplay.Summary(trend, visibleResults.Length);
    }

    private double ChartHeight => Math.Clamp(ActualHeight - 475, 88, 205);

    private void Records_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LabChart?.Content is ReportChart chart) chart.Height = ChartHeight;
    }

    private void Result_Changed(object sender, SelectionChangedEventArgs e) =>
        EditResult.IsEnabled = RemoveResult.IsEnabled = ResultGrid.SelectedItem is LabResult;

    private void AddResult_Click(object sender, RoutedEventArgs e)
    {
        var current = ResultGrid.SelectedItem as LabResult;
        EditLab(new(0, current?.Date ?? diaryDate, current?.Test ?? "", "", current?.Unit ?? "", ""));
    }

    private void EditResult_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is LabResult lab) EditLab(lab);
    }

    private void EditLab(LabResult lab)
    {
        if (HealthRecordEdit.Lab(this, store, lab, canChangeDate: true) is long id)
            RunRecordAction(() => ResultSaved(id));
    }

    private void AddPanel_Click(object sender, RoutedEventArgs e)
    {
        var date = (ResultGrid.SelectedItem as LabResult)?.Date ?? diaryDate;
        var panel = new LabPanelWindow(this, store, date);
        if (panel.ShowDialog() == true)
            RunRecordAction(() => ResultSaved(panel.FirstId, "Panel saved."));
    }

    private void ResultSaved(long id, string success = "Lab result saved.")
    {
        LoadResults(id);
        ActionStatus.Text = ResultGrid.SelectedItem is LabResult ? success : success + " Clear the filters to see the new record.";
    }

    private void RemoveResult_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not LabResult lab || !HealthRecordEdit.ConfirmRemoval(this, $"{lab.Test} from {lab.Date:d}")) return;
        RunRecordAction(() =>
        {
            store.RemoveLabResult(lab);
            LoadResults();
            ActionStatus.Text = "Lab result removed.";
        });
    }

    private void PreviewReport_Click(object sender, RoutedEventArgs e)
    {
        if (visibleResults.Length == 0) return;
        var range = VisibleRange();
        new HealthRecordReportWindow(this, visibleResults, medication.Where(change => range.Contains(change.Date)).ToArray(), range)
        {
            InitialGraphSeries = SelectedGraphSeries
        }.ShowDialog();
    }

    private void ViewGraph_Click(object sender, RoutedEventArgs e)
    {
        if (visibleResults.Length > 0)
            new LabGraphWindow(this, visibleResults, medication, VisibleRange(), SelectedGraphSeries).ShowDialog();
    }

    private LabSeriesKey? SelectedGraphSeries => ResultGrid.SelectedItem is LabResult selected
        ? LabSeriesKey.For(selected) : (LabFilter.SelectedItem as TestFilter)?.Key;

    private ReportRange VisibleRange() => new(From ?? visibleResults.Min(row => row.Date), To ?? visibleResults.Max(row => row.Date));

    private void LoadMedication(long? selectId = null)
    {
        medication = store.MedicationChanges();
        MedicationGrid.ItemsSource = medication;
        MedicationGrid.SelectedItem = medication.FirstOrDefault(row => row.Id == selectId);
    }

    private void Medication_Changed(object sender, SelectionChangedEventArgs e) =>
        EditMedicationButton.IsEnabled = RemoveMedicationButton.IsEnabled = MedicationGrid.SelectedItem is MedicationChange;

    private void AddMedication_Click(object sender, RoutedEventArgs e) => EditMedication(new(0, diaryDate, ""));

    private void EditMedication_Click(object sender, RoutedEventArgs e)
    {
        if (MedicationGrid.SelectedItem is MedicationChange change) EditMedication(change);
    }

    private void EditMedication(MedicationChange change)
    {
        if (HealthRecordEdit.PromptDated(this, "Medication change", change.Date, "Medication change as recorded", change.Note,
            (date, note) => store.SaveMedicationChange(change, date, note)) is not long id) return;
        RunRecordAction(() =>
        {
            LoadMedication(id);
            UpdateResults();
            ActionStatus.Text = "Medication change saved.";
        });
    }

    private void RemoveMedication_Click(object sender, RoutedEventArgs e)
    {
        if (MedicationGrid.SelectedItem is not MedicationChange change ||
            !HealthRecordEdit.ConfirmRemoval(this, $"the medication change from {change.Date:d}")) return;
        RunRecordAction(() =>
        {
            store.RemoveMedicationChange(change);
            LoadMedication();
            UpdateResults();
            ActionStatus.Text = "Medication change removed.";
        });
    }

    private void LoadDocuments(long? selectId = null)
    {
        var documents = store.MedicalDocuments();
        DocumentGrid.ItemsSource = documents;
        DocumentGrid.SelectedItem = documents.FirstOrDefault(row => row.Id == selectId);
    }

    private void Document_Changed(object sender, SelectionChangedEventArgs e)
    {
        var selected = DocumentGrid.SelectedItem as MedicalDocument;
        EditDocumentButton.IsEnabled = SaveCopy.IsEnabled = RemoveDocumentButton.IsEnabled = selected is not null;
        ViewPdfButton.IsEnabled = selected?.IsPdf == true;
    }

    private void ViewPdf_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentGrid.SelectedItem is MedicalDocument { IsPdf: true } document) ViewPdf(document);
    }

    private void Document_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(DocumentGrid, source) is not DataGridRow { Item: MedicalDocument { IsPdf: true } document }) return;
        e.Handled = true;
        ViewPdf(document);
    }

    private void Document_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None ||
            DocumentGrid.SelectedItem is not MedicalDocument { IsPdf: true } document) return;
        e.Handled = true;
        if (!e.IsRepeat) ViewPdf(document);
    }

    private void ViewPdf(MedicalDocument document) =>
        new MedicalPdfWindow(this, store, document).ShowDialog();

    private void AttachDocument_Click(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog
        {
            Title = "Attach a medical document",
            Filter = "Reports and images (*.pdf;*.png;*.jpg;*.jpeg)|*.pdf;*.png;*.jpg;*.jpeg|All files (*.*)|*.*"
        };
        if (open.ShowDialog(this) == true) AttachDocument(open.FileName);
    }

    private bool AttachDocument(string path)
    {
        if (attachingDocument) return false;
        attachingDocument = true;
        try
        {
            if (HealthRecordEdit.PromptDated(this, "Attach document", diaryDate, "Document title", Path.GetFileNameWithoutExtension(path),
                (date, title) => store.AddMedicalDocument(date, title, path)) is not long id) return false;
            RunRecordAction(() =>
            {
                LoadDocuments(id);
                ActionStatus.Text = "Document attached to your diary.";
            });
            return true;
        }
        finally { attachingDocument = false; }
    }

    private static string[]? DroppedPaths(DragEventArgs e) =>
        (e.AllowedEffects & DragDropEffects.Copy) != 0 && e.Data.GetDataPresent(DataFormats.FileDrop, autoConvert: false)
            ? e.Data.GetData(DataFormats.FileDrop, autoConvert: false) as string[] : null;

    private void Documents_DragOver(object sender, DragEventArgs e)
    {
        bool accepts = DroppedPaths(e) is { Length: > 0 };
        if (accepts) DocumentDropZone.SetResourceReference(Border.BorderBrushProperty, "FocusBorder");
        else ClearDocumentHighlight();
        e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Documents_DragLeave(object sender, DragEventArgs e) => ClearDocumentHighlight();

    private void ClearDocumentHighlight() => DocumentDropZone.BorderBrush = System.Windows.Media.Brushes.Transparent;

    private void Documents_Drop(object sender, DragEventArgs e)
    {
        var files = DroppedPaths(e)?.Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        ClearDocumentHighlight();
        e.Effects = files is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (files is not { Length: > 0 })
        {
            ActionStatus.Text = "Drop files from File Explorer.";
            return;
        }

        // Let File Explorer release the drag before opening a modal dialog.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!IsVisible || !DocumentsTab.IsSelected) return;
            int attached = 0;
            foreach (string path in files)
            {
                if (!AttachDocument(path)) break;
                attached++;
            }
            if (attached > 1) ActionStatus.Text = $"{attached:N0} documents attached to your diary.";
        });
    }

    private void EditDocument_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentGrid.SelectedItem is not MedicalDocument document ||
            HealthRecordEdit.PromptDated(this, "Attachment details", document.Date, "Document title", document.Title,
                (date, title) => store.UpdateMedicalDocument(document, date, title)) is not long id) return;
        RunRecordAction(() =>
        {
            LoadDocuments(id);
            ActionStatus.Text = "Attachment details saved.";
        });
    }

    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentGrid.SelectedItem is not MedicalDocument document) return;
        var dialog = new SaveFileDialog
        {
            Title = "Save a copy of the medical document", FileName = document.FileName,
            DefaultExt = Path.GetExtension(document.FileName), Filter = "All files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;
        RunRecordAction(() =>
        {
            store.SaveMedicalDocumentCopy(document, dialog.FileName);
            ActionStatus.Text = "Document copy saved.";
        });
    }

    private void RemoveDocument_Click(object sender, RoutedEventArgs e)
    {
        if (DocumentGrid.SelectedItem is not MedicalDocument document ||
            !HealthRecordEdit.ConfirmRemoval(this, $"the attachment “{document.Title}”")) return;
        RunRecordAction(() =>
        {
            store.RemoveMedicalDocument(document);
            LoadDocuments();
            ActionStatus.Text = "Attachment removed.";
        });
    }

    private void RunRecordAction(Action action)
    {
        ActionStatus.Text = "";
        try { action(); }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex) || ex is ArgumentException)
        {
            ActionStatus.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Health records", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
