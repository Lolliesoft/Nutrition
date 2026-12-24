using Microsoft.Maui.Controls.Shapes;

namespace CalorieContext.Mobile;

internal static class GuidePreferences
{
    // Device-local. Restoring somebody's backup must never schedule a tour on this device.
    private const string Key = "guided_tour_v1";
    internal static TourProgress Read() => TourProgress.Decode(Preferences.Default.Get(Key, ""));
    internal static void Save(TourProgress progress) => Preferences.Default.Set(Key, progress.Encode());
    internal static int ReadStep(ExtraTour tour) =>
        tour.Resume(Preferences.Default.Get($"{Key}_{tour.First}", tour.Start));
    internal static void SaveStep(ExtraTour tour, int index) =>
        Preferences.Default.Set($"{Key}_{tour.First}", tour.Resume(index));

    internal static TourProgress Visit()
    {
        var before = Read();
        var now = before.Visit(DailyNavigation.Today);
        if (before != now) Save(now);
        return now;
    }
}

internal sealed class HelpCentrePage : ContentPage
{
    private readonly Func<int, bool, Task>? start;
    private readonly SearchBar search = new() { Placeholder = "Search topics, e.g. Fitbit", AutomationId = "SearchHelp" };
    private readonly VerticalStackLayout topics = new() { Spacing = 8 };
    private readonly VerticalStackLayout intro = new() { Spacing = 8 };
    private readonly List<(Label Title, Border Card, List<(GuideLesson Lesson, Button Link, BoxView Rule)> Items)> groups = [];
    private readonly Label noResults = Caption("No matching lessons. Try a shorter word or clear the search to see every topic.");
    private bool opening;

    internal HelpCentrePage(Func<int, bool, Task>? start = null)
    {
        this.start = start;
        Title = "Help Centre";
        HideSoftInputOnTapped = true;
        if (start != null) BuildTours();
        else
        {
            intro.Add(Heading("Reading your diary", 21));
            intro.Add(Caption("Choose a date in Diary history to see your entries. All lessons are available here. Practice steps use the editable Dashboard."));
            intro.Add(Link("View my access", "HelpMyAccess", async () =>
            {
                if (opening) return;
                opening = true;
                try { await Navigation.PushAsync(new PremiumPage()); }
                finally { opening = false; }
            }));
        }
        intro.Add(Heading($"Browse all {DiaryGuide.Lessons.Length} lessons", 20));
        BuildTopics();
        search.TextChanged += (_, _) => FilterTopics();
        var layout = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)], Padding = new Thickness(14, 4, 14, 0) };
        layout.Add(search);
        layout.Add(new ScrollView { Content = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 6, 0, 24),
            Children = { intro, topics } } }, 0, 1);
        Content = layout;
        FilterTopics();
    }

    private void BuildTours()
    {
        var progress = GuidePreferences.Visit();
        var resume = progress.Step > 0 && !progress.Finished;
        var buttons = new VerticalStackLayout { Spacing = 4 };
        buttons.Add(Heading("Explore CalorieContext", 21));
        buttons.Add(Caption("Start with two parts of 10 steps each, or choose a short tour below. Read any lesson offline. Practising uses your own diary."));
        if (resume)
        {
            buttons.Add(Link($"Resume · {progress.Step + 1} of {DiaryGuide.CoreCount} · {DiaryGuide.Lessons[progress.Step].Title}",
                "ResumeGuide", () => Start(progress.Step, false)));
        }
        buttons.Add(Link(progress.Step == 0 ? "Start guided tour" : "Replay from the start", "ReplayGuide", () => Start(0, false), resume));
        buttons.Add(Link("Jump to part 2 · Discover more", "SecondGuide", () => Start(DiaryGuide.PerDay, false), true));
        if (progress.DaysUsed is 1 or 2 && !progress.Finished)
        {
            var prompts = new Switch { IsToggled = !progress.Disabled, AutomationId = "GuidePrompts" };
            SemanticProperties.SetDescription(prompts, "Offer the tour on my first two active days");
            prompts.Toggled += (_, e) => GuidePreferences.Save(GuidePreferences.Read().Offered() with { Disabled = !e.Value });
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
            var text = Caption("Offer the tour on my first two active days");
            text.VerticalOptions = LayoutOptions.Center;
            row.Add(text);
            row.Add(prompts, 1);
            buttons.Add(row);
        }
        intro.Add(Card(buttons));
        var paths = new VerticalStackLayout { Spacing = 6 };
        paths.Add(Heading("Short tours", 18));
        paths.Add(Caption("Each tour saves your place. Try a step, then use Back to return. Read every lesson even when the tool requires Premium."));
        paths.Add(Caption(PremiumAccess.Staged
            ? "Choose Trial & Premium to review dates, scanners, check-ins, reminders and diary history."
            : "This edition includes every tool. Trial limits described in these lessons do not apply."));
        foreach (var tour in DiaryGuide.ExtraTours.OrderByDescending(t => t.First == GuideTopic.AccessTimeline))
        {
            int step = GuidePreferences.ReadStep(tour);
            string position = step == tour.Start ? $"{tour.Count} steps" : $"Resume {step - tour.Start + 1} of {tour.Count}";
            paths.Add(Link($"{tour.Name} · {position}", $"Tour{tour.First}", () => Start(step, false), true));
        }
        intro.Add(Card(paths));
    }

    private async Task Start(int index, bool single)
    {
        if (opening || start == null) return;
        opening = true;
        try { await start(index, single); }
        finally { opening = false; }
    }

    private void BuildTopics()
    {
        foreach (var group in DiaryGuide.Lessons.Select((lesson, index) => (lesson, index))
                     .GroupBy(x => x.lesson.Category))
        {
            var title = Heading(group.Key, 17);
            topics.Add(title);
            var list = new VerticalStackLayout();
            var items = new List<(GuideLesson, Button, BoxView)>();
            foreach (var (lesson, index) in group)
            {
                var divider = new BoxView { HeightRequest = 1 };
                divider.SetDynamicResource(BoxView.ColorProperty, "Divider");
                list.Add(divider);
                var row = Link($"{lesson.Title}   ›", $"Help{lesson.Topic}", async () =>
                {
                    if (opening) return;
                    opening = true;
                    search.Unfocus();
                    try { await Navigation.PushAsync(Article(lesson, index)); }
                    finally { opening = false; }
                }, true);
                list.Add(row);
                items.Add((lesson, row, divider));
            }
            var card = Card(list, 4);
            topics.Add(card);
            groups.Add((title, card, items));
        }
        topics.Add(noResults);
    }

    // Retain the native controls while the keyboard is open. Rebuilding all the
    // Android button handlers on each keystroke can stall typing on slower devices.
    private void FilterTopics()
    {
        string query = search.Text ?? "";
        intro.IsVisible = string.IsNullOrWhiteSpace(query);
        bool any = false;
        foreach (var (title, card, items) in groups)
        {
            bool hasMatch = false;
            foreach (var (lesson, link, rule) in items)
            {
                bool match = lesson.Matches(query);
                link.IsVisible = match;
                rule.IsVisible = hasMatch && match;
                hasMatch |= match;
            }
            title.IsVisible = card.IsVisible = hasMatch;
            any |= hasMatch;
        }
        noResults.IsVisible = !any;
    }

    private ContentPage Article(GuideLesson lesson, int index)
    {
        var steps = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(18, 22) };
        var tour = DiaryGuide.ExtraFor(index);
        string course = tour?.Name ?? "Guided tour";
        steps.Add(Caption($"{course}   ·   Lesson {index - (tour?.Start ?? 0) + 1} of {tour?.Count ?? DiaryGuide.CoreCount}"));
        steps.Add(Heading(lesson.Title, 24));
        steps.Add(new Label { Text = lesson.Summary });
        var example = new VerticalStackLayout { Spacing = 10 };
        var path = Heading(lesson.Where, 16);
        path.SetDynamicResource(Label.TextColorProperty, "Accent");
        example.Add(path);
        example.Add(new Label { Text = lesson.Try });
        steps.Add(Card(example));
        steps.Add(Heading("Good to know", 17));
        steps.Add(new Label { Text = lesson.Tip });
        if (start != null && PremiumAccess.Allows(PremiumFeature.Diary))
        {
            steps.Add(Link("Show me on the dashboard", "ShowGuideStep", () => Start(index, true)));
            steps.Add(Caption("Try this step in your own diary. Your place in each tour stays saved."));
        }
        else steps.Add(Caption("Your diary is read-only. Practice steps are unavailable."));
        return new ContentPage { Title = "Help Centre", Content = new ScrollView { Content = steps } };
    }

    private static Label Heading(string text, int size)
    {
        var heading = new Label { Text = text, FontAttributes = FontAttributes.Bold, FontSize = size };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        return heading;
    }

    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    private static Border Card(View content, double vertical = 14)
    {
        var border = new Border { Content = content, Padding = new Thickness(14, vertical), StrokeShape = new RoundRectangle { CornerRadius = 16 } };
        border.SetDynamicResource(StyleProperty, "ReviewCard");
        return border;
    }

    private static Button Link(string text, string id, Func<Task> open, bool secondary = false)
    {
        var button = new Button { Text = text, AutomationId = id, LineBreakMode = LineBreakMode.WordWrap,
            Padding = new Thickness(8, 9), MinimumHeightRequest = 48, FontSize = 15 };
        if (secondary) button.SetDynamicResource(StyleProperty, "SecondaryButton");
        button.Clicked += async (_, _) => await open();
        return button;
    }
}
