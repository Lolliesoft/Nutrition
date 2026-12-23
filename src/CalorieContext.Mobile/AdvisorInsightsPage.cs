using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class AdvisorInsightsPage(DiaryStore diary, DailyNavigation navigation, DateOnly end)
    : PlannerSheet("Advisor insights")
{
    private enum Section { ForYou, Patterns, Gaps, Plans }
    private Section section;
    private AdvisorInsights report = null!;
    private AdvisorObservation[] observations = [];
    private HealthAdvisorSettings settings;
    private Dictionary<DateOnly, PlanReview> reviews = [];
    private ReviewRule? selected;
    private int length = 7, request, gapStart;
    private bool opening;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Load();
    }

    protected override void OnDisappearing()
    {
        request++;
        base.OnDisappearing();
    }

    private async Task Load()
    {
        int ticket = ++request;
        Body.IsEnabled = false;
        if (report == null && Body.Children.Count == 0) Body.Add(Note("Reading your diary…"));
        try
        {
            var (data, highlights) = await Task.Run(() =>
            {
                var snapshot = diary.ReadAdvisorInsights(end, length);
                return (snapshot, AdvisorObservation.Highlights(snapshot.Report));
            });
            if (ticket != request) return;
            (report, settings, reviews) = data;
            observations = highlights;
            Render();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        {
            if (ticket != request) return;
            Body.Clear();
            Body.Add(Note("Couldn’t load this review. Your diary hasn’t changed."));
            Body.Add(Tap("Try again", Load));
        }
        finally { if (ticket == request) Body.IsEnabled = true; }
    }

    private async Task Open(Page page)
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(page); }
        finally { opening = false; }
    }

    private static Button Choice(string title, bool active, Action action)
    {
        var b = Tap(title, () => { action(); return Task.CompletedTask; }, active);
        b.FontSize = 15;
        b.Padding = new Thickness(4, 6);
        if (!active) b.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        SemanticProperties.SetDescription(b, title + (active ? ", selected" : ""));
        return b;
    }

    private static Label Accent(string text, string color = "Accent")
    {
        var label = new Label { Text = text, FontAttributes = FontAttributes.Bold };
        label.SetDynamicResource(Label.TextColorProperty, color);
        return label;
    }

    private void Render()
    {
        Body.Clear();
        var tabs = new Grid { ColumnDefinitions = [new(), new(), new(), new()], ColumnSpacing = 4 };
        foreach (var tab in Enum.GetValues<Section>())
        {
            var button = Choice(tab == Section.ForYou ? "For you" : tab.ToString(), section == tab, () => { section = tab; Render(); });
            button.MinimumWidthRequest = 0;
            button.AutomationId = "Insights" + tab;
            tabs.Add(button, (int)tab);
        }
        Body.Add(tabs);
        if (section == Section.Plans) ShowPlans();
        else
        {
            var period = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            period.Add(Accent(report.Period));
            period.Add(Note(report.Coverage));
            var range = new Picker
            {
                Title = "Period", ItemsSource = new[] { "7 days", "30 days" },
                SelectedIndex = length == 7 ? 0 : 1, AutomationId = "InsightsLength", MinimumWidthRequest = 96
            };
            range.SelectedIndexChanged += async (_, _) =>
            {
                if (range.SelectedIndex < 0 || range.Parent == null) return;
                int value = range.SelectedIndex == 0 ? 7 : 30;
                if (value == length) return;
                length = value;
                gapStart = 0;
                await Load();
            };
            Body.Add(Pair(period, range, true));
            if (section == Section.ForYou) ShowObservations();
            else if (report.Patterns.Length == 0)
                Body.Add(Panel(Heading("Choose a check"), Note("Add a daily nutrient target or set a number in Advisor checks. You can still review planned foods under Plans.")));
            else if (section == Section.Gaps) ShowGaps();
            else ShowPatterns();
        }
        if (section != Section.Plans && report.Patterns.Length > 0)
        {
            if (section != Section.ForYou) Body.Add(Note(AdvisorInsights.Footnote));
            Body.Add(Tap("Preview summary", () => Open(new InsightsPreviewPage(report.Summary()))));
        }
        Body.Add(Pair(Tap("Daily targets", () => Open(new ReportSettingsPage(diary, selected?.Target.Field is >= 4 ? selected.Target.Field : 4))),
            Tap("Advisor checks", () => Open(new HealthAdvisorPage(diary, settings)))));
    }

    private async Task ShowSection(Section next, ReviewRule? rule = null)
    {
        if (rule != null) selected = rule;
        section = next;
        Render();
        if (Body.Parent is ScrollView scroll) await scroll.ScrollToAsync(0, 0, false);
    }

    private void ShowObservations()
    {
        if (report.LoggedDays == 0)
        {
            Body.Add(Panel(Heading("No food logged in this period"),
                Note("Choose another period or log a meal. Planned portions stay under Plans."),
                Tap("Open diary", () => navigation.OpenRecapDayAsync(this, end), true)));
            return;
        }
        if (report.Patterns.FirstOrDefault(p => p.Rule.Difference != null) is { } conflict)
            Body.Add(Panel(Heading($"{conflict.Rule.Title} · Review settings"),
                Note(conflict.Rule.Reference), Note(conflict.Rule.Difference!),
                Tap("Compare checks", () => ShowSection(Section.Patterns, conflict.Rule))));

        if (observations.Length > 0)
        {
            Body.Add(Note("Based on your current checks and logged portions. A complete day has a value for every logged portion. Plans are excluded."));
            foreach (var item in observations)
            {
                var check = item.Pattern;
                var day = item.Example;
                var example = Tap($"Review {day.Day:MMM d}", () => Open(new InsightDatePage(diary, navigation, day, check.Rule)));
                SemanticProperties.SetDescription(example, $"Review {check.Rule.Title} on {day.Day:MMMM d}");
                var pattern = Tap("See pattern", () => ShowSection(Section.Patterns, check.Rule));
                SemanticProperties.SetDescription(pattern, $"See pattern for {check.Rule.Title}");
                var card = Panel(Heading(check.Rule.Title), Note(check.Rule.Reference),
                    Accent(check.Summary + (check.Coverage == null ? "" : $" · {check.Coverage}")),
                    new Label { Text = item.Detail }, Pair(example, pattern));
                card.AutomationId = $"AdvisorObservation{check.Rule.Target.Field}";
                Body.Add(card);
            }
            Body.Add(Note(AdvisorInsights.Meaning));
        }
        else if (report.Patterns.FirstOrDefault(p => p.Rule.Difference == null) is { } single)
        {
            // One day's reading is useful before there is enough data for a comparison.
            // Preserve any known overage even if a portion is missing a value.
            var day = single.Dates.LastOrDefault(d => !d.Complete && d.Outside)
                ?? single.Dates.LastOrDefault(d => d.Complete) ?? single.Dates.Last(d => d.Logged);
            var reading = day.Readings.MinBy(r => r.Priority)!;
            Body.Add(Panel(Heading(single.Rule.Title), Note(single.Rule.Reference),
                Accent((reading.Meal == null ? "" : $"{reading.Meal} · ") + reading.Outcome,
                    reading.Over ? "HealthAlert" : "Accent"),
                Note("A comparison needs at least two days with a value for every logged portion."),
                Tap($"Review {day.Day:MMM d}", () => Open(new InsightDatePage(diary, navigation, day, single.Rule)))));
        }

        if (report.Gaps.FirstOrDefault() is { } gap)
            Body.Add(Panel(Heading("Incomplete entries"), Note($"{gap.Name} · {gap.Summary}"),
                Accent($"Missing {gap.Fields}", "HealthInfo"), Tap("Review missing amounts", () => ShowSection(Section.Gaps))));

        if (report.Routine is { } habit)
        {
            var message = $"You logged this meal on {habit.Days} of {report.LoggedDays} days with food.";
            if (habit.Food != null) message += $" {habit.Food} appeared on {habit.FoodDays} of those days.";
            Body.Add(Panel(Heading(habit.Meal), new Label { Text = message },
                Tap($"Open diary · {habit.Latest:MMM d}", () => navigation.OpenRecapDayAsync(this, habit.Latest))));
        }
        if (report.Patterns.Length == 0)
            Body.Add(Note("Choose a daily nutrient target or enter a numeric Advisor check to compare meals against your own settings."));
    }

    private void ShowPatterns()
    {
        var patterns = report.Patterns;
        var current = patterns.FirstOrDefault(p => p.Rule == selected) ?? patterns[0];
        selected = current.Rule;
        var picker = new Picker
        {
            Title = "Choose a nutrient check", AutomationId = "InsightsCheck",
            ItemsSource = patterns.Select(p => $"{p.Rule.Title} · {p.Rule.Target.Label}").ToArray(),
            SelectedIndex = Array.IndexOf(patterns, current), FontAttributes = FontAttributes.Bold
        };
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.Parent == null || picker.SelectedIndex < 0 || patterns[picker.SelectedIndex] == current) return;
            selected = patterns[picker.SelectedIndex].Rule;
            Render();
        };
        Body.Add(picker);
        var intro = new List<View> { Heading(current.Summary), Note(current.Rule.Reference) };
        if (current.Rule.Difference != null) intro.Add(Accent(current.Rule.Difference, "HealthAlert"));
        if (current.Coverage != null) intro.Add(Accent(current.Coverage, current.PartialOver > 0 ? "HealthAlert" : "HealthInfo"));
        if (current.Current.Complete > 0) intro.Add(Note(current.Comparison));
        if (current.Rule.PerMeal) intro.Add(Note(current.Scale));
        Body.Add(Panel(intro.ToArray()));
        if (report.LoggedDays == 0)
        {
            Body.Add(Note("No food logged in this period. Choose a different period or open the diary."));
            Body.Add(Tap("Open diary", () => navigation.OpenRecapDayAsync(this, end), true));
            return;
        }

        Body.Add(Heading("Daily checks"));
        Body.Add(Calendar(current));
        Body.Add(Note($"✓ Within target    ! {current.Condition}    ? Incomplete    – No food"));
        var detail = new List<View>();
        if (current.Gap != null) detail.Add(new Label { Text = current.Gap });
        if (current.Meal != null) detail.Add(Note(current.Meal.Summary));
        if (current.WeekSplit != null) detail.Add(Accent(current.WeekSplit));
        if (detail.Count > 0) Body.Add(Panel(detail.ToArray()));
        if (current.Foods.Length > 0)
        {
            var food = new Picker { Title = "Compare a recurring food", ItemsSource = current.Foods.Select(f => f.Name).ToArray(), SelectedIndex = 0 };
            var rates = Accent(current.Foods[0].Summary);
            var dates = Note("");
            void Compare()
            {
                if (food.SelectedIndex < 0) return;
                var f = current.Foods[food.SelectedIndex];
                rates.Text = f.Summary;
                dates.Text = "Logged on " + string.Join(", ", f.Dates.Select(d => d.ToString("MMM d")));
            }
            Compare();
            food.SelectedIndexChanged += (_, _) => Compare();
            Body.Add(Panel(Heading("Recurring foods"), Note($"Complete days {current.Condition} · At least two days in each group."),
                food, rates, dates, Note(AdvisorInsights.Meaning)));
        }
        Body.Add(Tap("Review portions", () => Open(new AdvisorReviewPage(diary, navigation, end, length, focus: current.Rule)), true));
        if (patterns.Length > 1)
        {
            Body.Add(Heading("Other checks"));
            foreach (var other in patterns.Where(p => p != current))
            {
                var pick = Tap(other.Rule.Title + "  ›", () => ShowSection(Section.Patterns, other.Rule));
                Body.Add(Panel(Pair(Accent(other.Summary), pick), Note(other.Rule.Reference +
                    (other.Coverage == null ? "" : " · " + other.Coverage))));
            }
        }
    }

    private Grid Calendar(CheckPattern p)
    {
        var grid = new Grid { ColumnSpacing = 3, RowSpacing = 4 };
        for (int col = 0; col < 7; col++) grid.ColumnDefinitions.Add(new());
        for (int i = 0; i < p.Dates.Length; i++)
        {
            var date = p.Dates[i];
            if (i % 7 == 0) grid.RowDefinitions.Add(new(GridLength.Auto));
            var day = Tap($"{date.Day:dd}\n{date.Mark}", () => Open(new InsightDatePage(diary, navigation, date, p.Rule)));
            day.FontSize = 14;
            day.Padding = new Thickness(0, 4);
            day.MinimumWidthRequest = 0;
            day.CornerRadius = 10;
            day.AutomationId = $"CheckDate{date.Day:yyyyMMdd}";
            day.SetDynamicResource(BackgroundColorProperty, !date.Logged ? "InactiveTab" : date.Outside ? "AccentSurface" : date.Complete ? "WaterSurface" : "CardSurface");
            day.SetDynamicResource(Button.TextColorProperty, !date.Logged ? "InactiveTabText" : date.Outside ? "HealthAlert" : date.Complete ? "WaterAccent" : "HealthInfo");
            SemanticProperties.SetDescription(day, date.Caption + ". Review date.");
            grid.Add(day, i % 7, i / 7);
        }
        return grid;
    }

    private void ShowGaps()
    {
        var gaps = report.Gaps;
        if (gapStart >= gaps.Length) gapStart = 0;
        if (gaps.Length == 0)
        {
            Body.Add(Panel(Heading(report.LoggedDays == 0 ? "No food logged" : "No missing amounts"),
                Note("This view checks logged portions for the nutrients in your current settings.")));
            return;
        }
        Body.Add(Heading("Missing amounts"));
        Body.Add(Note("Foods shown on the most dates come first. Enter an amount only if you can verify it for that portion."));
        foreach (var gap in gaps.Skip(gapStart).Take(6))
        {
            Body.Add(Panel(Heading(gap.Name), Accent(gap.Fields, "HealthInfo"), Pair(Note(gap.Summary),
                Tap("Review  ›", () => Open(new InsightGapPage(diary, end, length, gap.Name))), true)));
        }
        if (gaps.Length > 6)
        {
            var back = Choice("Previous", false, () => { gapStart -= 6; Render(); });
            var next = Choice("Next", false, () => { gapStart += 6; Render(); });
            back.IsEnabled = gapStart > 0;
            next.IsEnabled = gapStart + 6 < gaps.Length;
            Body.Add(Pair(back, next));
        }
    }

    private Task Plan(DateOnly day) => Open(new MealPlanWeekPage(diary, navigation.Catalog, day, navigation.SelectDay));

    private void ShowPlans()
    {
        Body.Add(Heading(report.PlanPeriod));
        Body.Add(Note("Logged food plus remaining plans for the selected date and the next six days. Only meals with drafts are checked against meal limits."));
        if (report.Outlook.Length == 0)
        {
            Body.Add(Panel(Heading("No meals planned"), Note("Draft a meal to preview its totals here.")));
            Body.Add(Tap("Open meal plan", () => Plan(end), true));
        }
        foreach (var day in report.Outlook)
        {
            var review = reviews[day.Day];
            var items = new List<View> { Heading($"{day.Day:ddd, MMM d} · {day.Planned} planned portion{(day.Planned == 1 ? "" : "s")}"),
                Accent(day.Summary, day.NewLimits > 0 ? "HealthAlert" : "Accent") };
            if (review.Report.Length > 0)
                items.Add(Tap(review.Heading, () => DisplayAlertAsync($"{day.Day:MMM d} · Advisor checks", review.Report, "Close")));
            items.Add(Pair(Tap("Open plan", () => Plan(day.Day)),
                Tap("Projection  ›", () => Open(new OutlookPage(diary, navigation, day.Day)), true)));
            Body.Add(Panel(items.ToArray()));
        }
    }
}

internal sealed class InsightDatePage(DiaryStore diary, DailyNavigation navigation, CheckDate date, ReviewRule rule)
    : PlannerSheet($"{date.Day:ddd, MMM d}")
{
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Body.Clear();
        try
        {
            var data = await Task.Run(() => diary.ReadAdvisorReview(date.Day));
            var result = data.Review.Results(1, false).FirstOrDefault(r => r.Rule == rule);
            Body.Add(Heading(rule.Title));
            if (result == null) Body.Add(Note("This check changed. Go back to refresh your review."));
            else
            {
                Body.Add(Note(rule.Reference));
                if (result.Readings.Length == 0) Body.Add(Note("No food logged."));
                foreach (var item in result.Readings.OrderBy(r => r.Priority))
                    Body.Add(Panel(Heading(item.Meal ?? "Daily total"), new Label { Text = item.Outcome },
                        Tap("Review portions  ›", () => Navigation.PushAsync(new AdvisorReviewPage(diary, navigation,
                            date.Day, focus: rule, detail: (item.Day, item.Meal))))));
            }
            Body.Add(Tap("Open diary", () => navigation.OpenRecapDayAsync(this, date.Day), true));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        { Body.Add(Note("Couldn’t read this date. Reopen it to retry.")); }
    }
}

internal sealed class InsightGapPage(DiaryStore diary, DateOnly end, int length, string name) : PlannerSheet("Missing amounts")
{
    private int offset;
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Load();
    }

    private async Task Load()
    {
        Body.Clear();
        try
        {
            var data = await Task.Run(() => diary.ReadAdvisorInsights(end, length));
            var gap = data.Report.Gaps.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
            Body.Add(Heading(name));
            if (gap == null) { Body.Add(Note("No missing amounts left for these checks.")); return; }
            if (offset >= gap.Portions.Length) offset = 0;
            foreach (var p in gap.Portions.Skip(offset).Take(6))
            {
                var controls = new List<View> { Heading($"{p.Date:ddd, MMM d} · {p.Meal}") };
                foreach (var missing in p.Rules)
                    controls.Add(Tap($"Review {missing.Field.Name.ToLowerInvariant()}  ›", () =>
                        Navigation.PushAsync(new NutrientCorrectionPage(diary, p.Id, missing.Field.Name))));
                Body.Add(Panel(controls.ToArray()));
            }
            if (gap.Portions.Length <= 6) return;
            var back = Tap("Previous", () => { offset -= 6; return Load(); });
            var next = Tap("Next", () => { offset += 6; return Load(); });
            back.IsEnabled = offset > 0;
            next.IsEnabled = offset + 6 < gap.Portions.Length;
            Body.Add(Pair(back, next));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        { Body.Add(Note("Couldn’t load these portions. Reopen this page to retry.")); }
    }
}

internal sealed class OutlookPage(DiaryStore diary, DailyNavigation navigation, DateOnly day) : PlannerSheet("Projected checks")
{
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Body.Clear();
        try
        {
            var data = await Task.Run(() => diary.ReadAdvisorInsights(day, 7));
            var plan = data.Report.Outlook.FirstOrDefault(p => p.Day == day);
            Body.Add(Heading($"{day:dddd, MMM d}"));
            if (plan == null) Body.Add(Note("No remaining plans on this date."));
            else if (plan.Checks.Length == 0) Body.Add(Note("Add a daily target or an Advisor limit to compare amounts."));
            else foreach (var check in plan.Checks)
            {
                var change = new Label { Text = check.Change, FontAttributes = FontAttributes.Bold };
                change.SetDynamicResource(Label.TextColorProperty, check.After.Over ? "HealthAlert" : "Accent");
                Body.Add(Panel(Heading(check.Title), Note(check.Rule.Reference), change, new Label { Text = check.Amounts },
                    Tap("Review portions  ›", () => Navigation.PushAsync(new AdvisorReviewPage(diary, navigation,
                        day, projected: true, focus: check.Rule, detail: (day, check.After.Meal))))));
            }
            Body.Add(Tap("Open meal plan", () => Navigation.PushAsync(new MealPlanWeekPage(diary, navigation.Catalog, day, navigation.SelectDay)), true));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException)
        { Body.Add(Note("Couldn’t read this plan. Reopen it to retry.")); }
    }
}

internal sealed class InsightsPreviewPage : PlannerSheet
{
    internal InsightsPreviewPage(string summary) : base("Summary preview")
    {
        Body.Add(Note("Includes your targets and totals. Food names, notes and plans are left out. Only copy if you want these details on your clipboard."));
        Body.Add(Panel(new Label { Text = summary }));
        var status = Note("");
        Body.Add(Tap("Copy summary", async () =>
        {
            try
            {
                await Clipboard.Default.SetTextAsync(summary);
                status.Text = "Copied to clipboard.";
            }
            catch (Exception ex) when (ex is FeatureNotSupportedException or InvalidOperationException)
            { status.Text = "Clipboard unavailable."; }
        }, true));
        Body.Add(status);
    }
}
