using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static CalorieContext.Core.NutritionComparisonRow;

namespace CalorieContext.Mobile;

public partial class MonthlyNutritionPage : ContentPage
{
    private readonly DiaryStore diary;
    private DateOnly month;
    private NutritionComparison? report;
    private int mode, request;
    private bool saving;

    internal MonthlyNutritionPage(DiaryStore diary, DateOnly date)
    {
        this.diary = diary;
        month = new(date.Year, date.Month, 1);
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!saving) await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        request++;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void Shift(object? sender, EventArgs e)
    {
        if (saving || sender == Earlier && month == DateOnly.MinValue ||
            sender == Later && month is { Year: 9999, Month: 12 }) return;
        month = month.AddMonths(sender == Earlier ? -1 : 1);
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        int id = ++request;
        var selected = month;
        Period.Text = selected.ToString("MMMM yyyy");
        Against.Text = "";
        Earlier.IsEnabled = selected != DateOnly.MinValue;
        Later.IsEnabled = selected is not { Year: 9999, Month: 12 };
        Save.IsEnabled = Details.IsVisible = false;
        Status.IsVisible = true;
        Status.Text = "Reading your month…";
        try
        {
            var data = await Task.Run(() => diary.ReadMonthReport(selected));
            if (request != id) return;
            report = data;
            Period.Text = data.Window.Period;
            Against.Text = data.Window.Against;
            Render();
            Status.IsVisible = false;
            Details.IsVisible = Save.IsEnabled = true;
            await Scroll.ScrollToAsync(0, 0, false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or FormatException or ArgumentException)
        {
            if (request == id) Status.Text = "Couldn’t read the month. Try another month or reopen this report.";
        }
    }

    private void Switch(object? sender, EventArgs e)
    {
        if (saving || sender is not Button button) return;
        mode = Modes.Children.IndexOf(button);
        Render();
    }

    private void Render()
    {
        if (report == null) return;
        foreach (var button in Modes.Children.OfType<Button>())
        {
            bool active = Modes.Children.IndexOf(button) == mode;
            button.SetDynamicResource(Button.BackgroundColorProperty, active ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (active ? ", selected" : ""));
        }
        Hint.Text = mode switch
        {
            0 => "Each average uses complete daily totals. Change is the selected average minus the previous one. Measures missing from both periods are omitted.",
            1 => "Saved plans take priority over drafts. Only days with both amounts count. A pattern requires at least three days and agreement on two thirds of them.",
            _ => report.Tables()[mode].Note
        };
        Cards.Children.Clear();
        if (mode == 3)
        {
            foreach (var day in report.Days.Where(d => d.Logged != null || d.Plan != null || d.Water != null))
            {
                var content = Card(day.Date.ToString("ddd, MMM d"), day.Plan == null ? "" : day.Source);
                if (day.Logged != null || day.Plan != null)
                    content.Add(new Label { FontSize = 14, Text = $"Plan {Number(day.Plan?.Calories)}  ·  Logged {Number(day.Logged?.Calories)}  ·  Target {Number(day.Goal.Targets.Calories)} kcal" });
                string waterGoal = day.Goal.Water is int goal ? $" / {Number(goal)}" : "";
                content.Add(new Label { FontSize = 14, Text = $"Water {Number(day.Water)}{waterGoal} mL" });
            }
            return;
        }

        static string DayCount(int count) => count == 1 ? "1 day" : $"{count} days";
        var rows = report.Metrics.Take(mode == 1 ? 4 : 5).Where(m => mode switch
        {
            0 => m.LoggedDays + m.PreviousDays > 0,
            1 => m.Pairs > 0,
            _ => m.TargetDays > 0
        });
        foreach (var m in rows)
        {
            var (a, b, labelA, labelB, detail) = mode switch
            {
                0 => (m.Previous, m.Logged, $"Previous · {DayCount(m.PreviousDays)}", $"Selected · {DayCount(m.LoggedDays)}", ""),
                1 => (m.Plan, m.Actual, "Planned", "Logged", $"{DayCount(m.Pairs)} compared · {m.Pattern}"),
                _ => (m.MeanTarget, m.TowardTarget, "Target", "Logged", $"{DayCount(m.TargetDays)} with both values")
            };
            var content = Card(m.Measure, a != null && b != null ? Delta(b - a) + " " + m.Unit : "—");
            var values = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 14 };
            double high = Math.Max(a ?? 0, b ?? 0);
            values.Add(Column(labelA, a, high, "WaterAccent"));
            values.Add(Column(labelB, b, high, "Accent"), 1);
            content.Add(values);
            if (detail.Length != 0)
                content.Add(new Label { Text = detail, FontSize = 13 });
        }
        if (Cards.Children.Count == 0)
            Hint.Text = mode switch
            {
                0 => "No complete daily totals yet. Log food or water, or choose another month.",
                1 => "No comparable days yet. A comparison requires both planned and logged food totals on the same day.",
                _ => "No comparable days yet. A comparison requires a target and a complete logged total for the same day."
            };
    }

    private VerticalStackLayout Card(string heading, string value)
    {
        var content = new VerticalStackLayout { Spacing = 8 };
        var header = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        var title = new Label { Text = heading, FontSize = 16, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        header.Add(title);
        var delta = new Label { Text = value, FontAttributes = FontAttributes.Bold, FontSize = 15 };
        delta.SetDynamicResource(Label.TextColorProperty, "Accent");
        header.Add(delta, 1);
        content.Add(header);
        var card = new Border { Content = content };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        Cards.Add(card);
        return content;
    }

    private static VerticalStackLayout Column(string name, double? amount, double high, string color)
    {
        var layout = new VerticalStackLayout { Spacing = 3 };
        var caption = new Label { Text = name, FontSize = 13 };
        caption.SetDynamicResource(StyleProperty, "Caption");
        layout.Add(caption);
        layout.Add(new Label { Text = Number(amount), FontSize = 18, FontAttributes = FontAttributes.Bold });
        var bar = new ProgressBar { HeightRequest = 6, Progress = high > 0 ? (amount ?? 0) / high : 0 };
        bar.SetDynamicResource(ProgressBar.ProgressColorProperty, color);
        bar.SetDynamicResource(ProgressBar.BackgroundColorProperty, "AccentSurface");
        layout.Add(bar);
        return layout;
    }

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving || report == null || Platform.CurrentActivity is not MainActivity activity) return;
        saving = true;
        NavigationPage.SetHasBackButton(this, false);
        Save.IsEnabled = Scroll.IsEnabled = Earlier.IsEnabled = Later.IsEnabled = false;
        try
        {
            var document = ReviewDocument.Monthly(report);
            string name = FormattableString.Invariant($"Nutrition-{month:yyyy-MM}.pdf");
            if (await AndroidFileDocument.SavePdfAsync(activity, name, stream => WeeklyReportPdf.Write(document, stream)))
                await DisplayAlertAsync("PDF saved", "All four monthly sections were saved.", "OK");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or ActivityNotFoundException or Java.IO.IOException or Java.Lang.RuntimeException)
        { await DisplayAlertAsync("Monthly nutrition", "Couldn’t save this PDF. Try another location.", "OK"); }
        finally
        {
            NavigationPage.SetHasBackButton(this, true);
            Save.IsEnabled = Scroll.IsEnabled = true;
            Earlier.IsEnabled = month != DateOnly.MinValue;
            Later.IsEnabled = month is not { Year: 9999, Month: 12 };
            saving = false;
        }
    }
}
