namespace CalorieContext.Mobile;

internal sealed class CelebrationSettingsPage : ContentPage
{
    private const string WeightKey = "celebrations.weight";
    private const string ActivityKey = "celebrations.activity";
    private const string SleepKey = "celebrations.sleep";
    private const string MotionKey = "celebrations.motion";

    internal static bool Weight => Preferences.Default.Get(WeightKey, true);
    internal static bool Activity => Preferences.Default.Get(ActivityKey, true);
    internal static bool Sleep => Preferences.Default.Get(SleepKey, true);
    internal static bool Motion => StreakMedal.AllowsMotion && Preferences.Default.Get(MotionKey, true);

    private readonly Switch motion = new() { AutomationId = "CelebrateMotion" };
    private readonly Label motionHint = Caption("");

    public CelebrationSettingsPage()
    {
        Title = "Celebrations";
        var body = new VerticalStackLayout
        {
            MaximumWidthRequest = 580, Spacing = 12, Padding = new Thickness(16, 12, 16, 28)
        };
        var heading = new Label { Text = "Choose what to celebrate", FontSize = 20, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        body.Add(heading);
        body.Add(Caption("Turning off a celebration keeps your goals, check-ins and progress intact."));
        AddGoal("Weight", "Weight progress", "Moving closer to your target, reaching milestones and meeting your goal.", WeightKey, Weight);
        AddGoal("Activity", "Activity goals", "Daily steps, distance and active calories. Weekly activity minutes, workouts and running distance.", ActivityKey, Activity);
        AddGoal("Sleep", "Sleep goal", "Meeting your sleep goal for the previous night.", SleepKey, Sleep);
        body.Add(Choice("Animations", motionHint, motion));
        body.Add(Caption("These choices save immediately on this device only. Manage streak badges and confetti separately in Settings → Diary streak."));
        Content = new ScrollView { Content = body };

        void AddGoal(string id, string title, string detail, string key, bool enabled)
        {
            var toggle = new Switch { AutomationId = "Celebrate" + id, IsToggled = enabled };
            toggle.Toggled += (_, e) => Preferences.Default.Set(key, e.Value);
            body.Add(Choice(title, Caption(detail), toggle));
        }
    }

    private static Border Choice(string title, Label detail, Switch toggle)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10,
            MinimumHeightRequest = 48
        };
        row.Add(new VerticalStackLayout
        {
            Spacing = 4, VerticalOptions = LayoutOptions.Center,
            Children = { new Label { Text = title, FontAttributes = FontAttributes.Bold }, detail }
        });
        toggle.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(toggle, title);
        row.Add(toggle, 1);
        var card = new Border { Content = row };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        return card;
    }

    private static Label Caption(string text)
    {
        var label = new Label { Text = text };
        label.SetDynamicResource(StyleProperty, "Caption");
        return label;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Window is { } window) window.Resumed += RefreshMotion;
        RefreshMotion(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        if (Window is { } window) window.Resumed -= RefreshMotion;
        base.OnDisappearing();
    }

    private void RefreshMotion(object? sender, EventArgs args)
    {
        // A system override should never overwrite the user's saved choice.
        motion.Toggled -= MotionChanged;
        motion.IsEnabled = StreakMedal.AllowsMotion;
        motion.IsToggled = Motion;
        motionHint.Text = motion.IsEnabled
            ? "Turn off motion to see the same celebrations as still images."
            : "Android animations are unavailable. Celebrations appear as still images.";
        motion.Toggled += MotionChanged;
    }

    private static void MotionChanged(object? sender, ToggledEventArgs args) =>
        Preferences.Default.Set(MotionKey, args.Value);
}
