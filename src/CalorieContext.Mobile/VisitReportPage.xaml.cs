using Android.Content;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record VisitPreviewRow(VisitSection Section, VisitRow Row, bool First)
{
    public string Heading => Section.Name;
    public string Explanation => Section.Explanation;
    public string Label => Row.Label;
    public string Value => Row.Value;
    public string Detail => Row.Detail;
    public bool HasDetail => Detail.Length != 0;
}

public partial class VisitReportPage : ContentPage
{
    private readonly DiaryStore diary;
    private VisitReport? preview;
    private bool busy;

    internal VisitReportPage(DiaryStore diary, DateOnly end)
    {
        this.diary = diary;
        InitializeComponent();
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        if (end > today) end = today;
        From.Date = BiometricHistory.Start(end, 28).ToDateTime(TimeOnly.MinValue);
        Through.Date = end.ToDateTime(TimeOnly.MinValue);
    }

    protected override bool OnBackButtonPressed()
    {
        if (busy) return true;
        if (preview == null) return base.OnBackButtonPressed();
        EditClicked(this, EventArgs.Empty);
        return true;
    }

    private void EditClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        preview = null;
        Preview.ItemsSource = null;
        Preview.IsVisible = Edit.IsVisible = Notice.IsVisible = false;
        Options.IsVisible = true;
        Proceed.Text = "Preview report";
    }

    private async void ProceedClicked(object? sender, EventArgs e)
    {
        if (busy) return;
        Person.Unfocus();
        Notice.IsVisible = false;
        busy = true;
        Options.IsEnabled = Actions.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            if (From.Date is not DateTime start || Through.Date is not DateTime end)
            {
                Notify("Choose both dates.");
                return;
            }
            if (preview is { } report)
            {
                Proceed.Text = "Saving…";
                if (Platform.CurrentActivity is MainActivity activity &&
                    await AndroidFileDocument.SavePdfAsync(activity, $"Health-report-{end:yyyy-MM-dd}.pdf",
                        stream => VisitReportPdf.Write(report, stream)))
                    Notify("Health report PDF saved.");
                else Notify("No PDF saved.");
                return;
            }

            var choice = new VisitOptions(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end),
                Food.IsToggled, Weights.IsToggled, Activity.IsToggled, Readings.IsToggled, Labs.IsToggled,
                Medicines.IsToggled, History.IsToggled, Notes.IsToggled, Advisor.IsToggled, Person.Text?.Trim() ?? "");
            if (choice.Error is string message)
            {
                Notify(message);
                return;
            }
            Proceed.Text = "Preparing…";
            var result = await Task.Run(() => diary.ReadVisitReport(choice));
            if (result.Count == 0)
            {
                Notify("No saved records match these dates and sections.");
                return;
            }
            preview = result;
            PreviewTitle.Text = result.Person.Length == 0 ? "Health report" : result.Person;
            PreviewRange.Text = result.Dates;
            PreviewCount.Text = $"{result.Sections.Length} {(result.Sections.Length == 1 ? "section" : "sections")} · {result.Count:N0} {(result.Count == 1 ? "row" : "rows")}";
            Preview.ItemsSource = result.Sections.SelectMany(s => s.Rows.Select((r, i) => new VisitPreviewRow(s, r, i == 0))).ToArray();
            Options.IsVisible = false;
            Preview.IsVisible = Edit.IsVisible = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or SqliteException or UnauthorizedAccessException
            or ActivityNotFoundException or Java.IO.IOException or Java.Lang.RuntimeException)
        {
            Notify(preview == null ? "Could not load saved records. Try again." : "Could not save the PDF. Try another location.");
        }
        finally
        {
            busy = false;
            Options.IsEnabled = Actions.IsEnabled = true;
            Proceed.Text = preview == null ? "Preview report" : "Save PDF";
            NavigationPage.SetHasBackButton(this, true);
        }
    }

    private void Notify(string message)
    {
        Notice.Text = message;
        Notice.IsVisible = true;
    }
}
