using Microsoft.Data.Sqlite;
using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

// Keep local records readable without building the editable dashboard, running
// its daily actions or handing entry objects to an editor, report or exporter.
internal sealed class DiaryHistoryPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly SemaphoreSlim reader = new(1, 1);
    private readonly VerticalStackLayout records = new() { Spacing = 10, AutomationId = "HistoryRecords" };
    private readonly Button previous, date, next;
    private DateOnly day;
    private int version;
    private bool opening;

    internal DiaryHistoryPage(DiaryStore diary, DateOnly day)
    {
        this.diary = diary;
        this.day = day;
        Title = "Diary history";

        previous = ActionButton("‹", "HistoryPrevious", () => MoveAsync(-1));
        next = ActionButton("›", "HistoryNext", () => MoveAsync(1));
        SemanticProperties.SetDescription(previous, "Previous day");
        SemanticProperties.SetDescription(next, "Next day");
        // The calendar sets this local date before popping. OnAppearing loads it once.
        date = Link("Choose a date", "HistoryCalendar", () => new DiaryCalendarPage(diary, this.day, chosen => this.day = chosen));
        SemanticProperties.SetHint(date, "Open the diary calendar");
        var days = new Grid { ColumnSpacing = 6, ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        days.Add(previous);
        days.Add(date, 1);
        days.Add(next, 2);

        var body = new VerticalStackLayout { Padding = new Thickness(16, 14, 16, 32), Spacing = 10, MaximumWidthRequest = 620 };
        body.Add(Heading("Your diary is read-only"));
        body.Add(Caption("Choose a date to see what you logged. Premium is required to add or edit entries, restore a diary or export a copy."));
        body.Add(Link("View Premium", "HistoryPremium", () => new PremiumPage(PremiumFeature.Diary), primary: true));
        body.Add(days);
        body.Add(records);
        body.Add(Heading("Help and settings"));
        body.Add(Link("Help Centre", "HistoryHelp", () => new HelpCentrePage()));
        body.Add(Link("Notifications", "HistoryNotifications", () => new NotificationSettingsPage()));
        body.Add(Link("Privacy and permissions", "HistoryPrivacy", () => new PrivacyPage()));
        body.Add(Link("Terms of service", "HistoryTerms", () => new AboutPolicyPage(AboutTopic.Terms)));
        Content = new ScrollView { Content = body };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync(day);
    }

    protected override void OnDisappearing()
    {
        ++version;
        base.OnDisappearing();
    }

    internal Task OpenTodayAsync() => LoadAsync(DailyNavigation.Today);

    private Task MoveAsync(int offset) =>
        LoadAsync(DateOnly.FromDayNumber(Math.Clamp(day.DayNumber + offset, 0, DateOnly.MaxValue.DayNumber)));

    private async Task LoadAsync(DateOnly selected)
    {
        int request = ++version;
        day = selected;
        previous.IsEnabled = selected > DateOnly.MinValue;
        next.IsEnabled = selected < DateOnly.MaxValue;
        date.Text = selected.ToString("ddd, MMM d, yyyy");
        records.Clear();
        records.Add(Caption("Loading entries…"));
        // Rapid navigation can queue multiple days. Let the active read finish,
        // skip superseded dates and only render the current selection.
        await reader.WaitAsync();
        try
        {
            if (version != request) return;
            var (overview, checks, readings) = await Task.Run(() => (
                diary.ReadDailyOverview(selected, DailyNavigation.Today),
                diary.ReadCheckInDay(selected),
                diary.ReadBiometrics(selected, 1).Readings.Where(r => r.Metric != BioMetric.Weight).ToArray()));
            if (version != request) return;
            records.Clear();
            ShowRecords(overview, checks, readings);
        }
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException
            or ArgumentOutOfRangeException or OverflowException or FormatException)
        {
            if (version != request) return;
            records.Clear();
            records.Add(Caption("Couldn’t read this day. Choose another date or try again."));
            records.Add(ActionButton("Try again", "HistoryRetry", () => LoadAsync(day)));
        }
        finally { reader.Release(); }
    }

    private void ShowRecords(DailyOverview overview, CheckInDay checks, BiometricReading[] readings)
    {
        var food = overview.Food;
        if (food.Meals.Any(m => m.HasEntries))
        {
            var totals = Section("Food logged");
            totals.Add(new Label { Text = Total(food.Calories, "kcal"), FontSize = 23, FontAttributes = FontAttributes.Bold });
            totals.Add(Caption($"Protein {Total(food.Protein, "g")} · Carbs {Total(food.Carbs, "g")} · Fat {Total(food.Fat, "g")}"));
            foreach (var meal in food.Meals.Where(m => m.HasEntries))
            {
                var entries = Section($"{meal.Name} · {meal.Energy}");
                foreach (var entry in meal)
                {
                    entries.Add(new Label { Text = entry.Name });
                    entries.Add(Caption(entry.PortionDescription is { } portion ? $"{portion} · {entry.Energy}" : entry.Energy));
                }
            }
        }
        if (overview.Water.Entries.Count > 0)
        {
            var water = Section($"Water · {overview.Water.Unit.Format(overview.Water.Millilitres)}");
            foreach (var drink in overview.Water.Entries)
                water.Add(Caption($"{drink.TimeAdded} · {drink.Amount}"));
        }
        if (checks.Weight != null || checks.Activities.Count > 0 || readings.Length > 0)
        {
            var health = Section("Check-ins");
            if (checks.Weight is { } weight) health.Add(new Label { Text = $"Weight · {weight.Format(weight.Unit)}" });
            foreach (var activity in checks.Activities)
                health.Add(new Label { Text = $"{activity.Name} · {activity.Details}" });
            foreach (var reading in readings)
            {
                health.Add(new Label { Text = $"{Measurement.For(reading.Metric).Name} · {reading.Amount} {reading.Unit}" });
                health.Add(Caption(reading.Description));
                if (!string.IsNullOrWhiteSpace(reading.Note)) health.Add(new Label { Text = reading.Note });
            }
        }
        if (overview.Medications.Count != 0)
        {
            var meds = Section(SavedMedication.SectionTitle);
            foreach (var log in overview.Medications)
            {
                meds.Add(new Label { Text = log.Name });
                if (log.Details is { Length: > 0 } details) meds.Add(Caption(details));
            }
        }
        if (!string.IsNullOrWhiteSpace(overview.Note))
            Section("Diary notes").Add(new Label { Text = overview.Note });
        if (records.Children.Count == 0)
            records.Add(Caption("No diary entries for this date. Tap the date to find another day. The calendar marks days with food logged."));
    }

    private static string Total(DiaryProgress value, string unit) => value.Logged.Subtotal is double amount
        ? $"{amount:0.#} {unit}" + (value.Logged.IsComplete ? "" : " known")
        : "—";

    private VerticalStackLayout Section(string title)
    {
        var items = new VerticalStackLayout { Spacing = 6 };
        items.Add(Heading(title));
        var card = new Border { Padding = 14, Content = items, StrokeShape = new RoundRectangle { CornerRadius = 16 } };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        records.Add(card);
        return items;
    }

    private static Label Heading(string text)
    {
        var label = new Label { Text = text, FontSize = 18, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private Button Link(string text, string id, Func<Page> page, bool primary = false) =>
        ActionButton(text, id, async () =>
        {
            if (opening || Navigation.NavigationStack.LastOrDefault() != this) return;
            opening = true;
            try { await Navigation.PushAsync(page()); }
            finally { opening = false; }
        }, primary);

    private static Button ActionButton(string text, string id, Func<Task> run, bool primary = false)
    {
        var button = new Button { Text = text, AutomationId = id, MinimumWidthRequest = 48, MinimumHeightRequest = 48,
            Padding = new Thickness(8, 6), LineBreakMode = LineBreakMode.WordWrap };
        if (!primary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        button.Clicked += async (_, _) => await run();
        return button;
    }
}
