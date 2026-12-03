using System.Windows;
using System.Windows.Controls;

namespace NutritionDiary.Wpf;

internal sealed partial class LabPanelWindow : Window
{
    private sealed record Panel(string Name, Row[] Rows);

    private sealed class Row(string test)
    {
        public string Test { get; } = test;
        public string Result { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Range { get; set; } = "";
        public bool ReportedCritical { get; set; }
    }

    private static readonly (string Name, string[] Tests)[] Panels =
    [
        ("Liver", ["ALT", "AST", "ALP", "GGT", "Bilirubin, total", "Albumin"]),
        ("Kidney", ["Creatinine, serum", "eGFR", "Urea", "BUN", "Potassium", "Phosphorus"]),
        ("Thyroid", ["TSH", "Free T4", "Free T3"]),
        ("Cholesterol and lipids", ["Cholesterol, total", "LDL cholesterol", "HDL cholesterol", "Non-HDL cholesterol", "Triglycerides"]),
        ("Blood glucose and HbA1c", ["Glucose, fasting", "Glucose, random", "HbA1c"]),
        ("Blood pressure and pulse", ["Systolic blood pressure", "Diastolic blood pressure", "Heart rate"])
    ];

    private readonly Store store;
    internal long FirstId { get; private set; }

    internal LabPanelWindow(Window owner, Store store, DateOnly date)
    {
        this.store = store;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        PanelDate.Text = ReportRange.Key(date);
        PanelChoice.ItemsSource = Panels.Select(panel => new Panel(panel.Name, panel.Tests.Select(test => new Row(test)).ToArray())).ToArray();
        PanelChoice.SelectedIndex = 0;
        Loaded += (_, _) => PanelChoice.Focus();
    }

    private void Panel_Changed(object sender, SelectionChangedEventArgs e)
    {
        PanelRows.ItemsSource = (PanelChoice.SelectedItem as Panel)?.Rows;
        PanelStatus.Text = "";
    }

    private void SavePanel_Click(object sender, RoutedEventArgs e)
    {
        if (PanelChoice.SelectedItem is not Panel panel) return;
        try
        {
            var date = HealthRecordEdit.Date(PanelDate.Text.Trim());
            var rows = panel.Rows.Where(row => !string.IsNullOrWhiteSpace(row.Result) ||
                !string.IsNullOrWhiteSpace(row.Unit) || !string.IsNullOrWhiteSpace(row.Range) || row.ReportedCritical).ToArray();
            if (rows.Length == 0) throw new ArgumentException("Enter at least one result.");
            if (rows.FirstOrDefault(row => string.IsNullOrWhiteSpace(row.Result)) is Row incomplete)
                throw new ArgumentException($"Enter the result for {incomplete.Test} or clear that row.");
            FirstId = store.SaveLabPanel(rows.Select(row => new LabResult(0, date, row.Test, row.Result, row.Unit, row.Range)
                { Source = PanelSource.Text, ReportedCritical = row.ReportedCritical }).ToArray())[0];
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ArgumentException || HealthRecordEdit.IsRecordError(ex))
        {
            PanelStatus.Text = ex.Message;
        }
    }
}
