using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed class AdvisorReviewPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly DailyNavigation navigation;
    private readonly DateOnly day;
    private readonly ReviewRule? focus;
    private readonly (DateOnly Day, string? Meal)? detail;
    private readonly ScrollView scroll = new();
    private readonly VerticalStackLayout body = new() { Spacing = 10, Padding = new Thickness(14, 10, 14, 26) };
    private HealthAdvisorSettings settings;
    private AdvisorReview? review;
    private int days, version, offset;
    private bool projected, opening;

    internal AdvisorReviewPage(DiaryStore diary, DailyNavigation navigation, DateOnly day, int days = 1,
        bool projected = false, ReviewRule? focus = null, (DateOnly Day, string? Meal)? detail = null)
    {
        this.diary = diary;
        this.navigation = navigation;
        this.day = day;
        this.days = days;
        this.projected = projected;
        this.focus = focus;
        this.detail = detail;
        Title = detail != null ? "Food portions" : focus?.Title ?? "Nutrition review";
        scroll.Content = body;
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.All, Children = { scroll } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int request = ++version;
        body.IsEnabled = false;
        if (review == null) body.Add(Note("Reading your diary…"));
        try
        {
            var snapshot = await Task.Run(() => diary.ReadAdvisorReview(day));
            if (request != version) return;
            (review, settings) = snapshot;
            if (review.PlannedCount == 0) projected = false;
            ShowReview();
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException or IOException)
        {
            if (request != version) return;
            body.Clear();
            body.Add(Note("Couldn’t read this diary. Reopen Nutrition review to try again."));
        }
        finally { if (request == version) body.IsEnabled = true; }
    }

    protected override void OnDisappearing()
    {
        version++;
        base.OnDisappearing();
    }

    private void ShowReview()
    {
        if (review == null) return;
        body.Clear();
        if (detail == null)
        {
            body.Add(Heading(review.Period(days)));
            if (focus == null)
            {
                var periods = new Grid { ColumnDefinitions = [new(), new(), new()], ColumnSpacing = 6 };
                foreach (var (length, index) in new[] { (1, 0), (7, 1), (30, 2) })
                {
                    var choice = Action(length == 1 ? "Day" : $"{length} days", () =>
                    {
                        days = length;
                        projected = false;
                        ShowReview();
                    }, days == length);
                    choice.AutomationId = $"ReviewDays{length}";
                    periods.Add(choice, index);
                }
                body.Add(periods);
                if (days == 1 && review.Rules.Length != 0)
                {
                    var forecast = Action("Projected", () => { projected = true; ShowReview(); }, projected);
                    forecast.IsEnabled = review.PlannedCount > 0;
                    if (!forecast.IsEnabled) DiaryProgressView.StyleUnavailableProjection(forecast);
                    forecast.AutomationId = "ReviewProjected";
                    body.Add(Pair(Action("Consumed", () => { projected = false; ShowReview(); }, !projected), forecast));
                }
            }
            if (review.Rules.Length > 0) body.Add(Note(review.Scope(days, projected)));
        }
        if (review.Rules.Length == 0)
        {
            var empty = Card();
            empty.Add(Heading("Choose what to review"));
            empty.Add(Note("Set a daily nutrient goal or enter a number for an enabled Health Advisor check. You can use either or both."));
        }
        else if (focus == null)
        {
            foreach (var result in review.Results(days, projected))
            {
                var rule = result.Rule;
                var card = Card();
                var link = Link("Details  ›", () => new AdvisorReviewPage(diary, navigation, day, days, projected, rule));
                SemanticProperties.SetDescription(link, $"Review {rule.Title}, {rule.Reference}");
                link.AutomationId = $"ReviewDetails{rule.Target.Field}{(int)rule.Source}";
                var top = new Grid { ColumnDefinitions = [new(), new(GridLength.Auto)], ColumnSpacing = 6 };
                var labels = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
                labels.Add(Heading(rule.Title));
                labels.Add(Note(rule.Reference));
                top.Add(labels);
                top.Add(link, 1);
                card.Add(top);
                Summary(card, result);
                if (result.Missing != null) card.Add(Note(result.Missing));
            }
        }
        else
        {
            var result = review.Results(days, projected).FirstOrDefault(r => r.Rule.PerMeal == focus.PerMeal &&
                r.Rule.Target.Field == focus.Target.Field && (r.Rule.Source & focus.Source) != 0);
            if (result == null) body.Add(Note("The settings for this check changed. Go back to see the updated list."));
            else if (detail is { } key)
            {
                var reading = result.Readings.FirstOrDefault(r => r.Day == key.Day && r.Meal == key.Meal);
                if (reading == null) body.Add(Note("This entry is no longer in the diary."));
                else Portions(result.Rule, reading);
                return;
            }
            else Distribution(result);
        }
        var options = Card();
        options.Add(Heading("Review settings"));
        options.Add(Note("These comparisons use your current settings, even for past dates. Reviewing a day leaves your goals unchanged."));
        options.Add(Pair(Link("Daily targets", () => new ReportSettingsPage(diary, focus?.Target.Field is >= 4 ? focus.Target.Field : 4)),
            Link("Advisor checks", () => new HealthAdvisorPage(diary, settings))));
    }

    private void Summary(VerticalStackLayout card, ReviewResult result)
    {
        var rule = result.Rule;
        var active = rule.PerMeal || review == null ? null : DailyNutrientTarget.ForReview(rule.Target.Field, review.Rules);
        if (days == 1 && active?.Target == rule.Target && result.Readings is [var reading] &&
            DashboardBar.NutrientProgress(reading.Balance) is { } bar)
            card.Add(bar);
        var value = new Label { Text = result.Summary, FontAttributes = FontAttributes.Bold };
        // Highlight a day over its limit without colouring a whole period's average as an alert.
        value.SetDynamicResource(Label.TextColorProperty, days == 1 && result.Over > 0 ? "HealthAlert" : "Accent");
        card.Add(value);
        if (active?.Other != null)
        {
            if (rule.Target != active.Target) card.Add(Note($"Dashboard · {active.Origin} · {active.Target.Label}"));
            else if (active.Other.Maximum) card.Add(Note("The Dashboard uses this lower limit."));
            else if (rule.Difference != null) card.Add(Note(rule.Difference));
            else card.Add(Note("The Dashboard shows this limit alongside your personal goal in the nutrient details."));
        }
        else if (rule.Difference != null) card.Add(Note(rule.Difference));
    }

    private void Distribution(ReviewResult result)
    {
        var rule = result.Rule;
        var summary = Card();
        summary.Add(Heading(rule.Reference));
        Summary(summary, result);
        if (days > 1)
            summary.Add(Note(result.Comparison ?? "Comparisons need two complete totals in each period."));
        if (result.Pattern != null) summary.Add(new Label { Text = result.Pattern });
        if (result.Missing != null) summary.Add(Note(result.Missing));
        if (days == 1 && !rule.PerMeal && result.Readings.Length > 0)
        {
            if (rule.Target.Field >= 4)
                summary.Add(Link("Meal breakdown & alternatives", () => new NutrientDayPage(diary, navigation.Catalog, day,
                    DiaryNutrient.Optional.Single(n => n.Name == rule.Field.Name), projected)));
            Portions(rule, result.Readings[0]);
            return;
        }
        if (result.Readings.Length == 0) return;
        body.Add(Heading(rule.PerMeal ? "Review a meal" : "Review a day"));
        Pager(result.Readings, r => body.Add(Link($"{r.Title}\n{r.Outcome}", () =>
            new AdvisorReviewPage(diary, navigation, day, days, projected, rule, (r.Day, r.Meal)))));
    }

    private void Portions(ReviewRule rule, ReviewReading reading)
    {
        if (detail != null)
        {
            var info = Card();
            info.Add(Heading(rule.Title + " · " + reading.Title));
            info.Add(Note(rule.Reference));
            info.Add(new Label { Text = reading.Outcome, FontAttributes = FontAttributes.Bold });
        }
        body.Add(Action($"Open diary · {reading.Day:MMM d}", async () =>
            await navigation.OpenRecapDayAsync(this, reading.Day)));
        if (!reading.Balance.Complete)
            body.Add(Note("Missing values come first. Check the portion on the label. Correct a logged portion here or edit planned foods in Meal plan."));
        Pager(reading.Foods.OrderBy(p => p.Value(rule).HasValue).ThenByDescending(p => p.Value(rule)).ToArray(), p =>
        {
            var row = Card();
            row.Add(Heading(p.Food.Name));
            row.Add(Note(p.Caption));
            if (p.Value(rule) is double amount)
            {
                var text = reading.Balance.Amount(amount);
                if (reading.Balance.Total is > 0) text += $" · {amount / reading.Balance.Known:0.#%} of {(rule.PerMeal ? "meal" : "total")}";
                row.Add(new Label { Text = text });
            }
            else if (p.Planned) row.Add(Note("Missing " + rule.Field.Name.ToLowerInvariant()));
            else row.Add(Link($"Enter {rule.Field.Name.ToLowerInvariant()} for this portion", () =>
                new NutrientCorrectionPage(diary, p.Food.Id, rule.Field.Name)));
        });
    }

    private void Pager<T>(T[] rows, Action<T> add)
    {
        const int size = 8;
        if (offset >= rows.Length) offset = 0;
        foreach (var row in rows.Skip(offset).Take(size)) add(row);
        if (rows.Length <= size) return;
        void Move(int step)
        {
            offset += step;
            ShowReview();
            _ = scroll.ScrollToAsync(0, 0, false);
        }
        var back = Action("‹  Previous", () => Move(-size));
        var next = Action("Next  ›", () => Move(size));
        back.IsEnabled = offset > 0;
        next.IsEnabled = offset + size < rows.Length;
        body.Add(Note($"{offset + 1}–{Math.Min(rows.Length, offset + size)} of {rows.Length}"));
        body.Add(Pair(back, next));
    }

    private VerticalStackLayout Card()
    {
        var stack = new VerticalStackLayout { Spacing = 7 };
        var card = new Border { Content = stack };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        body.Add(card);
        return stack;
    }

    private static Label Heading(string text)
    {
        var label = new Label { Text = text, FontAttributes = FontAttributes.Bold, FontSize = 17 };
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    private static Label Note(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private static Grid Pair(View left, View right)
    {
        var grid = new Grid { ColumnDefinitions = [new(), new()], ColumnSpacing = 6 };
        grid.Add(left);
        grid.Add(right, 1);
        return grid;
    }

    private static Button Action(string text, Action run, bool active = false)
    {
        var button = new Button { Text = text, LineBreakMode = LineBreakMode.WordWrap, MinimumHeightRequest = 46,
            FontSize = 15, Padding = new Thickness(10, 6) };
        button.SetDynamicResource(StyleProperty, active ? "ActionButton" : "SecondaryButton");
        if (!active) button.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        else SemanticProperties.SetDescription(button, text + " selected");
        button.Clicked += (_, _) => run();
        return button;
    }

    private Button Link(string text, Func<ContentPage> page) => Action(text, async () =>
    {
        if (opening) return;
        opening = true;
        try { await Navigation.PushAsync(page()); }
        finally { opening = false; }
    });
}
