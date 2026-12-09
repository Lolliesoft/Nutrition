using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class LabPanelRow(string name)
{
    public string Test { get; } = name;
    public string Result { get; set; } = "";
    public string Unit { get; set; } = "";
    public string ReferenceRange { get; set; } = "";

    internal bool IsEntered => !string.IsNullOrWhiteSpace(Result) || !string.IsNullOrWhiteSpace(Unit)
        || !string.IsNullOrWhiteSpace(ReferenceRange);
}

public partial class HealthLabPanelPage : ContentPage
{
    private static readonly (string Name, string[] Tests)[] Panels =
    [
        ("Liver", ["ALT", "AST", "ALP", "GGT", "Bilirubin, total", "Albumin"]),
        ("Kidney", ["Creatinine, serum", "eGFR", "Urea", "BUN", "Potassium", "Phosphorus"]),
        ("Thyroid", ["TSH", "Free T4", "Free T3"]),
        ("Cholesterol and lipids", ["Cholesterol, total", "LDL cholesterol", "HDL cholesterol", "Non-HDL cholesterol", "Triglycerides"]),
        ("Blood glucose and HbA1c", ["Glucose, fasting", "Glucose, random", "HbA1c"]),
        ("Blood pressure and pulse", ["Systolic blood pressure", "Diastolic blood pressure", "Heart rate"])
    ];

    private readonly DiaryStore diary;
    private readonly LabPanelRow[][] drafts = Panels.Select(panel => panel.Tests.Select(test => new LabPanelRow(test)).ToArray()).ToArray();
    private bool saving;

    internal HealthLabPanelPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        InitializeComponent();
        ResultDate.Date = day.ToDateTime(TimeOnly.MinValue);
        PanelChoice.ItemsSource = Panels.Select(panel => panel.Name).ToArray();
        PanelChoice.SelectedIndex = 0;
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private void PanelChanged(object? sender, EventArgs e)
    {
        if (PanelChoice.SelectedIndex >= 0)
            BindableLayout.SetItemsSource(Rows, drafts[PanelChoice.SelectedIndex]);
        Status.IsVisible = false;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || PanelChoice.SelectedIndex < 0)
            return;
        if (ResultDate.Date is not DateTime date)
        {
            ShowStatus("Choose a result date.");
            return;
        }

        var entered = drafts[PanelChoice.SelectedIndex].Where(row => row.IsEntered).ToArray();
        if (entered.Length == 0)
        {
            ShowStatus("Enter at least one reported result.");
            return;
        }
        if (entered.FirstOrDefault(row => string.IsNullOrWhiteSpace(row.Result)) is { } incomplete)
        {
            ShowStatus($"Enter the reported value for {incomplete.Test} or clear that row.");
            return;
        }

        var day = DateOnly.FromDateTime(date);
        var results = entered.Select(row => new HealthLabResult(0, day, row.Test, row.Result, row.Unit ?? "",
            row.ReferenceRange ?? "", LabSource.Text ?? "")).ToArray();
        saving = true;
        SaveButton.IsEnabled = Form.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        Status.IsVisible = false;
        try
        {
            await Task.Run(() => diary.SaveLabPanel(results));
            await Navigation.PopAsync();
        }
        catch (ArgumentException error)
        {
            ShowStatus(error.Message);
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowStatus("The panel could not be saved. Try again.");
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = Form.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.IsVisible = true;
        SemanticScreenReader.Default.Announce(text);
    }
}
