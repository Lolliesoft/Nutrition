using Android.Content;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using static CalorieContext.Core.NutritionComparisonRow;

namespace CalorieContext.Mobile;

public partial class MonthlyNutritionPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly FoodCatalog catalog;
    private DateOnly month;
    private MonthWindow? custom;
    private bool binding, openingDay, comparison;
    private string? measure;
    private int page;
    private const int PageSize = 10;
    private double returnOffset;
    private NutritionComparison? report;
    private int mode, request;
    private bool saving;
    private HealthAdvisorSettings advisor;

    internal MonthlyNutritionPage(DiaryStore diary, FoodCatalog catalog, DateOnly date)
    {
        this.diary = diary;
        this.catalog = catalog;
        month = new(date.Year, date.Month, 1);
        InitializeComponent();
        Modes.ItemsSource = ReportPreferences.Sections;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!saving) await LoadAsync(returnOffset);
    }

    protected override void OnDisappearing()
    {
        request++;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => saving || base.OnBackButtonPressed();

    private async void Shift(object? sender, EventArgs e)
    {
        if (saving || custom.HasValue || sender == Earlier && month == DateOnly.MinValue ||
            sender == Later && month is { Year: 9999, Month: 12 }) return;
        month = month.AddMonths(sender == Earlier ? -1 : 1);
        await ChangeWindow(null);
    }

    private Task ChangeWindow(MonthWindow? choice)
    {
        goalPage = -1;
        custom = choice;
        page = 0;
        DatePanel.IsVisible = false;
        RangeButton.Text = "Custom";
        return LoadAsync();
    }

    private async void ResetMonth(object? sender, EventArgs e) => await ChangeWindow(null);

    private void ToggleDates(object? sender, EventArgs e)
    {
        if (saving) return;
        bool visible = DatePanel.IsVisible = !DatePanel.IsVisible;
        RangeButton.Text = visible ? "Close" : "Custom";
        Details.IsVisible = !visible && report != null;
        Save.IsEnabled = Details.IsVisible;
        if (visible) SetDates(custom ?? MonthWindow.For(month, DailyNavigation.Today));
    }

    private static void Set(DatePicker picker, DateOnly day)
    {
        var value = day.ToDateTime(TimeOnly.MinValue);
        if (value < picker.MinimumDate) picker.MinimumDate = value;
        if (value > picker.MaximumDate) picker.MaximumDate = value;
        picker.Date = value;
    }

    private static DateOnly Get(DatePicker picker) => picker.Date is DateTime date
        ? DateOnly.FromDateTime(date) : throw new ArgumentException("Choose all four dates.");

    private void SetDates(MonthWindow range)
    {
        Set(StartA, range.Start);
        Set(EndA, range.End);
        Set(StartB, range.Previous ?? range.Start);
        Set(EndB, range.PreviousEnd ?? range.End);
        DateHint.Text = "Both end dates count. Each period can cover up to a year (366 days).";
    }

    private async void Preset(object? sender, EventArgs e)
    {
        if (!saving && sender is Button { CommandParameter: string text } && int.TryParse(text, out int days))
            await ChangeWindow(MonthWindow.Recent(DailyNavigation.Today, days));
    }

    private void WholeMonths(object? sender, EventArgs e)
    {
        try
        {
            var a = Get(StartA);
            var b = Get(StartB);
            SetDates(MonthWindow.FullMonths(a, b));
        }
        catch (ArgumentException ex) { DateHint.Text = ex.Message; }
    }

    private async void ApplyDates(object? sender, EventArgs e)
    {
        try
        {
            var window = MonthWindow.Custom(Get(StartA), Get(EndA), Get(StartB), Get(EndB));
            await ChangeWindow(window);
        }
        catch (ArgumentException ex) { DateHint.Text = ex.Message; }
    }

    private async Task LoadAsync(double offset = 0)
    {
        int id = ++request;
        var selected = custom ?? MonthWindow.For(month, DailyNavigation.Today);
        report = null;
        Title = "Nutrition reports";
        Period.Text = selected.Period;
        Against.Text = selected.Against;
        Earlier.IsVisible = Later.IsVisible = !selected.IsCustom;
        Reset.IsVisible = selected.IsCustom;
        Earlier.IsEnabled = month != DateOnly.MinValue;
        Later.IsEnabled = month is not { Year: 9999, Month: 12 };
        RangeButton.IsEnabled = Save.IsEnabled = Details.IsVisible = false;
        Status.IsVisible = true;
        Status.Text = "Reading diary…";
        try
        {
            await pending;
            var (data, settings, stored) = await Task.Run(() => (diary.ReadNutritionReport(selected),
                diary.ReadHealthAdvisorSettings(), diary.WithReports(x => x.Read())));
            if (request != id) return;
            preferences = stored;
            if (mode != stored.View) goalPage = -1;
            mode = stored.View;
            measure = stored.Measure >= 0 ? NutritionField.Food[stored.Measure].Name : null;
            advisor = settings;
            report = data;
            Render();
            Status.IsVisible = false;
            Details.IsVisible = Save.IsEnabled = !DatePanel.IsVisible;
            returnOffset = 0;
            await Scroll.ScrollToAsync(0, offset, false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or FormatException or ArgumentException)
        {
            if (request == id) Status.Text = "Couldn’t load the diary. Try another date range or reopen this report.";
        }
        finally { if (request == id) RangeButton.IsEnabled = true; }
    }

    private void Switch(object? sender, EventArgs e)
    {
        if (binding || saving || Modes.SelectedIndex < 0 || Modes.SelectedIndex == mode) return;
        mode = Modes.SelectedIndex;
        goalPage = -1;
        page = 0;
        Render();
    }

    private static void Highlight(Button button, bool active)
    {
        button.SetDynamicResource(Button.BackgroundColorProperty, active ? "Accent" : "AccentSurface");
        button.SetDynamicResource(Button.TextColorProperty, active ? "AccentText" : "Accent");
        SemanticProperties.SetDescription(button, button.Text + (active ? ", selected" : ""));
    }

    private void Render()
    {
        if (report == null) return;
        binding = true;
        Modes.SelectedIndex = mode;
        binding = false;
        GapFilters.IsVisible = mode is >= 5 and <= 8;
        GapMeasure.IsVisible = mode != 6;
        Paging.IsVisible = false;
        Cards.Children.Clear();
        if (mode is >= 5 and <= 8) { RenderNutrientView(); RememberSelection(); return; }
        RememberSelection();
        if (mode >= 9) { RenderGoals(); return; }
        if (mode == 3)
        {
            Hint.Text = "Tap a date to review its diary. Plans and logged calories are separate.";
            var days = report.Days.Where(d => d.HasData).ToArray();
            if (days.Length == 0) Hint.Text = "No food, meal plans or water recorded in these dates.";
            foreach (var day in Slice(days))
            {
                var content = DateCard(day);
                if (day.Logged != null || day.Plan != null)
                {
                    string source = day.Plan == null ? "" : $"  ·  {day.Source} plan {Number(day.Plan.Calories)} kcal";
                    content.Add(new Label { FontSize = 14, Text = $"Logged {Number(day.Logged?.Calories)} kcal{source}" });
                    if (day.Goal.Targets.Calories is double target)
                        content.Add(new Label { FontSize = 14, Text = $"Target {Number(target)} kcal" });
                }
                string waterGoal = day.Goal.Water is int goal ? $" / {Number(goal)}" : "";
                content.Add(new Label { FontSize = 14, Text = $"Water {Number(day.Water)}{waterGoal} mL" });
            }
            return;
        }

        Hint.Text = mode switch
        {
            0 or 4 => "Daily averages use complete food days for each nutrient. Change is selected minus comparison. A dash means unavailable.",
            1 => "Saved plans take priority over drafts. Only days with both amounts count. A pattern requires at least three days and agreement on two thirds of them.",
            _ => "Logged amounts and targets on the same days, before activity adjustments."
        };
        static string DayCount(int count) => count == 1 ? "1 day" : $"{count} days";
        var rows = (mode == 4 ? report.Metrics.Skip(5) : report.Metrics.Take(mode == 1 ? 4 : 5)).Where(m => mode switch
        {
            0 or 4 => m.LoggedDays + m.PreviousDays > 0 || m.HasGaps,
            1 => m.Pairs > 0,
            _ => m.TargetDays > 0
        });
        foreach (var m in rows)
        {
            var (a, b, labelA, labelB, detail) = mode switch
            {
                0 or 4 => (m.Previous, m.Logged, $"Comparison · {DayCount(m.PreviousDays)}", $"Selected · {DayCount(m.LoggedDays)}", ""),
                1 => (m.Plan, m.Actual, "Planned", "Logged", $"{m.Pairs} compared · {m.Pattern}"),
                _ => (m.MeanTarget, m.TowardTarget, "Target", "Logged", $"{DayCount(m.TargetDays)} with both values")
            };
            var content = Card(m.Measure, a != null && b != null ? Delta(b - a) + " " + m.Unit : "—");
            var values = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 14 };
            double high = Math.Max(a ?? 0, b ?? 0);
            values.Add(Column(labelA, a, high, "WaterAccent"));
            values.Add(Column(labelB, b, high, "Accent"), 1);
            content.Add(values);
            if (detail.Length != 0) content.Add(new Label { Text = detail, FontSize = 13 });
            if (mode is 0 or 4 && m.HasGaps)
            {
                var show = Link(m.GapSummary + "  ›");
                SemanticProperties.SetDescription(show, m.Name + ". " + m.GapSummary + ". Show foods");
                show.Clicked += async (_, _) =>
                {
                    mode = 5;
                    measure = m.Name;
                    comparison = m.MissingDays == 0;
                    page = 0;
                    Render();
                    await Scroll.ScrollToAsync(0, 0, false);
                };
                content.Add(show);
            }
        }
        if (Cards.Children.Count == 0)
            Hint.Text = mode switch
            {
                0 or 4 => "No recorded amounts yet. Log food or choose other dates.",
                1 => "No comparable days yet. A comparison requires both planned and logged food totals on the same day.",
                _ => "No comparable days yet. A comparison requires a target and a complete logged total for the same day."
            };
    }

    private static Button Link(string text)
    {
        var button = new Button { Text = text, FontSize = 14, LineBreakMode = LineBreakMode.WordWrap, Padding = new Thickness(6, 4) };
        button.SetDynamicResource(StyleProperty, "SecondaryButton");
        return button;
    }

    private VerticalStackLayout DateCard(NutritionDate day)
    {
        var content = new VerticalStackLayout { Spacing = 6 };
        var link = Link($"{day.Date:ddd, MMM d, yyyy}    ›");
        SemanticProperties.SetDescription(link, $"Open diary for {day.Date:D}");
        link.Clicked += async (_, _) =>
        {
            if (openingDay || saving) return;
            openingDay = true;
            returnOffset = Scroll.ScrollY;
            try
            {
                var root = new ReportDiaryPage(diary, catalog, day.Date, mode == 5 ? measure : null);
                var modal = new NavigationPage(root);
                modal.SetDynamicResource(NavigationPage.BarBackgroundColorProperty, "ToolbarBackground");
                modal.SetDynamicResource(NavigationPage.BarTextColorProperty, "ToolbarText");
                await Navigation.PushModalAsync(modal);
            }
            finally { openingDay = false; }
        };
        content.Add(link);
        var border = new Border { Content = content };
        border.SetDynamicResource(StyleProperty, "ReviewCard");
        Cards.Add(border);
        return content;
    }


    private void ShowInsights(NutritionDate[] dates, NutritionField field, string period)
    {
        if (mode == 6)
        {
            Hint.Text = period + "\nComplete days as a share of days with food. The most missing portions appear first.";
            if (!dates.Any(x => x.Logged != null)) { Hint.Text = period + "\nNo foods logged."; return; }
            foreach (var row in Slice(NutrientInsights.CoverageFor(dates)))
            {
                var content = Card(row.Field.Name, $"{row.Percent:0.#}%");
                content.Add(Meter(row.Percent.GetValueOrDefault() / 100));
                content.Add(new Label { FontSize = 14, Text = $"{row.Complete} of {row.Logged} days complete" });
                if (row.MissingEntries == 0) continue;
                var gaps = Link($"Review missing portions ({row.MissingEntries})  ›");
                gaps.Clicked += async (_, _) =>
                {
                    measure = row.Field.Name;
                    mode = 5;
                    page = 0;
                    Render();
                    await Scroll.ScrollToAsync(0, 0, false);
                };
                content.Add(gaps);
            }
            return;
        }
        var info = NutrientInsights.For(dates, field);
        if (mode == 7)
        {
            Hint.Text = period + "\n" + info.ContributionNote;
            foreach (var food in Slice(info.Contributors))
            {
                var content = Card(food.Name, $"{food.Share * 100:0.#}%");
                content.Add(Meter(food.Share));
                content.Add(new Label { Text = $"{food.Amount:N2} {field.Unit}  ·  " +
                    (food.Count == 1 ? "1 portion" : $"{food.Count} portions"), FontSize = 14 });
            }
            return;
        }

        Hint.Text = period + "\n" + info.Coverage.Description;
        double? limit = field.Name switch
        {
            "Sodium" when advisor.Sodium.Enabled => advisor.Sodium.Target,
            "Saturated fat" when advisor.SaturatedFat.Enabled => advisor.SaturatedFat.Target,
            "Protein" when advisor.Kidney.Enabled => advisor.Kidney.ProteinMaximum,
            "Phosphorus" when advisor.Kidney.Enabled => advisor.Kidney.PhosphorusMaximum,
            "Potassium" when advisor.Kidney.Enabled => advisor.Kidney.PotassiumMaximum,
            _ => null
        };
        if (info.Readings.Length == 0)
            Hint.Text += "\nNo complete days to plot. Check Missing data or choose another period.";
        else
        {
            var content = Card(field.Name, field.Unit);
            var chart = new GraphicsView { HeightRequest = 165 };
            var label = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold,
                HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
            var prev = Link("‹");
            var next = Link("›");
            SemanticProperties.SetDescription(prev, "Previous complete day");
            SemanticProperties.SetDescription(next, "Next complete day");
            SemanticProperties.SetDescription(chart, "Drag to select a complete day");
            var steps = new Grid { ColumnDefinitions = [new(48), new(GridLength.Star), new(48)], ColumnSpacing = 4 };
            steps.Add(prev);
            steps.Add(label, 1);
            steps.Add(next, 2);
            content.Add(steps);
            content.Add(chart);
            content.Add(new Label { Text = "Drag or use the arrows to review complete days.", FontSize = 13 });
            var points = info.Readings.Select(p => new DatedReading(p.Day, p.Amount)).ToArray();
            new HistoryPlot(chart, prev, next, connect: false).Show(dates[0].Date, dates[^1].Date, points,
                i => label.Text = $"{points[i].Day:MMM d, yyyy}\n{points[i].Value:N2} {field.Unit}");
        }
        if (info.LimitSummary(limit) is string text)
            Card("Health Advisor", "").Add(new Label { Text = text, FontSize = 15 });
    }

    private static ProgressBar Meter(double fraction)
    {
        var bar = new ProgressBar { HeightRequest = 6, Progress = fraction };
        bar.SetDynamicResource(ProgressBar.ProgressColorProperty, "WaterAccent");
        bar.SetDynamicResource(ProgressBar.BackgroundColorProperty, "AccentSurface");
        return bar;
    }

    private void RenderNutrientView()
    {
        if (report == null) return;
        var options = report.Metrics.Where(m => m.Name != "Water").ToArray();
        var selected = options.FirstOrDefault(x => x.Name == measure) ?? options.FirstOrDefault(x => x.HasGaps) ?? options[0];
        if (mode == 5 && measure == null) comparison = selected.MissingDays == 0 && selected.ComparisonMissingDays > 0;
        measure = selected.Name;
        binding = true;
        GapMeasure.ItemsSource ??= options.Select(x => x.Measure).ToArray();
        GapMeasure.SelectedIndex = Array.IndexOf(options, selected);
        binding = false;
        GapSelected.Text = mode != 5 ? "Selected" : $"Selected ({selected.MissingDays})";
        GapComparison.Text = mode != 5 ? "Comparison" : $"Comparison ({selected.ComparisonMissingDays})";
        Highlight(GapSelected, !comparison);
        Highlight(GapComparison, comparison);
        var dates = comparison ? report.ComparisonDays : report.Days;
        string period = comparison ? report.Window.Against : report.Window.Period;
        var field = NutritionField.Food.Single(f => f.Name == selected.Name);
        if (mode != 5) { ShowInsights(dates, field, period); return; }
        var days = report.GapDays(measure, comparison).ToArray();
        Hint.Text = period + "\n" + (days.Length > 0
            ? $"These foods lack a {measure.ToLowerInvariant()} value. Each listed day is excluded from this average only."
            : (comparison ? report.ComparisonDays : report.Days).Any(x => x.Logged != null)
                ? "Every logged food reports this value." : "No foods logged in these dates.");
        var common = NutrientInsights.For(dates, field).FrequentGaps.Where(g => g.Entries > 1).Take(3).ToArray();
        if (common.Length > 0 && page == 0)
        {
            var frequent = Card("Repeated gaps", "");
            foreach (var gap in common)
                frequent.Add(new Label { Text = $"{gap.Name} · {gap.Entries} portions", FontSize = 14 });
        }
        foreach (var day in Slice(days))
        {
            var content = DateCard(day);
            foreach (var gap in day.Gaps.Where(f => f.Lacks(selected.Name)))
            {
                content.Add(new Label { FontSize = 14, Text = $"{gap.Meal}  ·  {gap.Name}" });
                if (gap.EntryId <= 0) continue;
                var correct = Link("Add " + selected.Name + "  ›");
                correct.Clicked += async (_, _) =>
                {
                    if (openingDay || saving) return;
                    openingDay = true;
                    returnOffset = Scroll.ScrollY;
                    try { await Navigation.PushAsync(new NutrientCorrectionPage(diary, gap.EntryId, selected.Name)); }
                    finally { openingDay = false; }
                };
                content.Add(correct);
            }
        }
    }

    private void MeasureChanged(object? sender, EventArgs e)
    {
        if (binding || mode < 5 || report == null || GapMeasure.SelectedIndex < 0) return;
        var field = report.Metrics.Where(m => m.Name != "Water").ElementAt(GapMeasure.SelectedIndex);
        if (measure == field.Name) return;
        measure = field.Name;
        page = 0;
        Render();
    }

    private void SwitchPeriod(object? sender, EventArgs e)
    {
        comparison = sender == GapComparison;
        page = 0;
        Render();
    }

    private IEnumerable<T> Slice<T>(T[] days)
    {
        int last = Math.Max(0, (days.Length - 1) / PageSize);
        page = Math.Clamp(page, 0, last);
        Paging.IsVisible = last > 0;
        PageBack.IsEnabled = page > 0;
        PageNext.IsEnabled = page < last;
        PageCount.Text = $"{page + 1} of {last + 1}";
        return days.Skip(page * PageSize).Take(PageSize);
    }

    private async void ChangePage(object? sender, EventArgs e)
    {
        page += sender == PageNext ? 1 : -1;
        Render();
        await Scroll.ScrollToAsync(0, 0, false);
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
        if (!await PremiumAccess.RequireAsync(this, PremiumFeature.Progress)) return;
        saving = true;
        NavigationPage.SetHasBackButton(this, false);
        Save.IsEnabled = Scroll.IsEnabled = Earlier.IsEnabled = Later.IsEnabled = false;
        try
        {
            var document = ReviewDocument.Monthly(report, preferences.Goals);
            string name = report.Window.FileName;
            if (await AndroidFileDocument.SavePdfAsync(activity, name, stream => WeeklyReportPdf.Write(document, stream),
                PremiumFeature.Progress))
                await DisplayAlertAsync("PDF saved", "All sections were saved. Food names are omitted.", "OK");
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
