using Android.Content;

namespace CalorieContext.Mobile;

internal sealed record LabReportPreviewRow(string Title, string? Value = null, string? Details = null)
{
    public bool HasValue => !string.IsNullOrWhiteSpace(Value);
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
}

public partial class HealthLabReportPage : ContentPage
{
    private readonly IReadOnlyList<HealthLabResult> results;
    private readonly IReadOnlyList<MedicationChange> changes;
    private readonly string[] tests;
    private IReadOnlySet<string> selected;
    private HealthLabReport? preview;
    private bool ready;
    private bool saving;

    internal HealthLabReportPage(IReadOnlyList<HealthLabResult> results, IReadOnlyList<MedicationChange> changes,
        DateOnly? day, string? search)
    {
        this.results = results;
        this.changes = changes;
        tests = results.Select(row => row.Test).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        string filter = search?.Trim() ?? "";
        selected = tests.Where(name => name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        InitializeComponent();
        SetDate(From, day ?? results.Min(row => row.Day));
        SetDate(Through, day ?? results.Max(row => row.Day));
        ready = true;
        ShowPreview();
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private static void SetDate(DatePicker picker, DateOnly value)
    {
        var date = value.ToDateTime(TimeOnly.MinValue);
        if (date < picker.MinimumDate)
            picker.MinimumDate = date;
        if (date > picker.MaximumDate)
            picker.MaximumDate = date;
        picker.Date = date;
    }

    private void DateChanged(object? sender, DateChangedEventArgs e) => ShowPreview();
    private void MedicationToggled(object? sender, ToggledEventArgs e) => ShowPreview();

    private async void TestsClicked(object? sender, EventArgs e) =>
        await Navigation.PushAsync(new LabReportTestsPage(tests, selected, choices =>
        {
            selected = choices;
            ShowPreview();
        }));

    private void ShowPreview()
    {
        if (!ready)
            return;
        ChooseTests.Text = selected.Count == tests.Length ? "Tests · All" : $"Tests · {selected.Count} of {tests.Length}";
        Notice.IsVisible = false;
        preview = null;
        if (From.Date is not DateTime start || Through.Date is not DateTime end || end < start)
        {
            Summary.Text = "Choose an end date on or after the start date.";
            Entries.ItemsSource = Array.Empty<LabReportPreviewRow>();
            SavePdf.IsEnabled = false;
            return;
        }

        preview = HealthLabReport.Create(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end), selected,
            IncludeMedication.IsToggled, results, changes);
        int count = preview.Results.Count;
        Summary.Text = count == 0 ? "No lab results in this selection." : $"{count:N0} {(count == 1 ? "result" : "results")} · {preview.DateRange}";
        var rows = preview.Results.Select(result => new LabReportPreviewRow(result.Test, result.DisplayValue,
            result.HasReferenceRange ? $"{result.Details}\n{result.ReferenceText}" : result.Details)).ToList();
        if (preview.IncludeMedicationChanges)
        {
            rows.Add(new("Medication changes", Details: preview.Changes.Count == 0 ? "No changes in this period." : null));
            rows.AddRange(preview.Changes.Select(change => new LabReportPreviewRow(change.Name, change.Details, change.Notes)));
        }
        Entries.ItemsSource = rows;
        SavePdf.IsEnabled = !saving && count > 0;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || preview is not { Results.Count: > 0 } report || Platform.CurrentActivity is not MainActivity activity)
            return;
        saving = true;
        Filters.IsEnabled = SavePdf.IsEnabled = false;
        Notice.IsVisible = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            if (await AndroidFileDocument.SavePdfAsync(activity, $"CalorieContext-Lab-report-{report.Through:yyyy-MM-dd}.pdf",
                stream => HealthLabReportPdf.Write(report, stream)))
                ShowNotice("Lab report PDF saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.RuntimeException)
        {
            ShowNotice("The lab report could not be saved. Try another location.");
        }
        finally
        {
            saving = false;
            Filters.IsEnabled = true;
            SavePdf.IsEnabled = preview is { Results.Count: > 0 };
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void ShowNotice(string message)
    {
        Notice.Text = message;
        Notice.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
