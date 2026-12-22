namespace CalorieContext.Mobile;

internal sealed class StreakPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly StreakHistory history;
    private readonly StreakMedal medal = new(104);
    private readonly Label title = new() { FontSize = 22, FontAttributes = FontAttributes.Bold,
        HorizontalTextAlignment = TextAlignment.Center, AutomationId = "StreakBadgeTitle" };
    private readonly Label body = new() { HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label earned = new() { HorizontalTextAlignment = TextAlignment.Center };
    private readonly Button replay = new() { Text = "Replay celebration", AutomationId = "ReplayStreakBadge" };
    private readonly Switch visible = new() { AutomationId = "ShowDiaryStreak" };
    private readonly Switch celebrate = new() { AutomationId = "CelebrateMilestones" };
    private readonly Switch confetti = new() { AutomationId = "ShowStreakConfetti" };
    private readonly Dictionary<int, Button> buttons = [];
    private StreakOptions saved;
    private StreakBadge selected;
    private bool saving;

    internal StreakPage(DiaryStore diary, StreakHistory history)
    {
        this.diary = diary;
        this.history = history;
        saved = history.Options;
        selected = StreakBadge.All.LastOrDefault(item => history.Earned.ContainsKey(item.Days)) ?? StreakBadge.All[0];
        Title = "Diary streak";
        var stack = new VerticalStackLayout { Padding = new Thickness(16, 12, 16, 30), Spacing = 12 };
        stack.Add(new Label { Text = $"Current streak · {DiaryStreak.Format(history.Streak.Current)}\nLongest streak · {DiaryStreak.Format(history.Streak.Longest)}",
            FontAttributes = FontAttributes.Bold, AutomationId = "StreakHistoryTotals" });
        var hero = new VerticalStackLayout { Spacing = 8, Children = { medal, title, body, earned, replay } };
        var card = new Border { Content = hero };
        card.SetDynamicResource(StyleProperty, "ReviewCard");
        stack.Add(card);
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level2);
        earned.SetDynamicResource(StyleProperty, "Caption");
        replay.Clicked += (_, _) =>
        {
            medal.Celebrate(confetti.IsToggled);
            SemanticScreenReader.Default.Announce($"{selected.Title} {selected.Message}");
        };
        var heading = new Label { Text = "Milestone badges", FontSize = 18, FontAttributes = FontAttributes.Bold };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        stack.Add(heading);
        var choices = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star)],
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], RowSpacing = 6, ColumnSpacing = 6
        };
        foreach (var item in StreakBadge.All)
        {
            var choice = new Button
            {
                AutomationId = $"StreakBadge{item.Days}", FontSize = 14, Padding = 4,
                LineBreakMode = LineBreakMode.WordWrap, MinimumWidthRequest = 0,
                Text = $"{item.Days} days\n{(history.Earned.ContainsKey(item.Days) ? "Earned" : "Locked")}"
            };
            choice.Clicked += (_, _) =>
            {
                SelectBadge(item);
                if (replay.IsVisible && replay.IsEnabled) medal.Celebrate(confetti.IsToggled);
            };
            choices.Add(choice, buttons.Count % 3, buttons.Count / 3);
            buttons.Add(item.Days, choice);
        }
        stack.Add(choices);
        stack.Add(new Label { Text = "Log food on consecutive days to earn badges. Missed a day? Your badges stay with you." });
        var toggles = new VerticalStackLayout { Spacing = 2 };
        var settings = new Border { Content = toggles };
        settings.SetDynamicResource(StyleProperty, "ReviewCard");
        stack.Add(settings);
        AddToggle(visible, "Show streak on Dashboard", saved.Visible);
        AddToggle(celebrate, "Celebrate milestones", saved.Celebrate);
        AddToggle(confetti, "Confetti", saved.Confetti);
        var note = new Label { Text = "Celebrations appear on Today. Confetti respects your phone’s animation settings." };
        note.SetDynamicResource(StyleProperty, "Caption");
        stack.Add(note);
        SelectBadge(selected);
        Content = new ScrollView { Content = stack };
        Disappearing += (_, _) => medal.Stop();

        void AddToggle(Switch toggle, string caption, bool value)
        {
            var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], MinimumHeightRequest = 48 };
            row.Add(new Label { Text = caption, VerticalOptions = LayoutOptions.Center });
            SemanticProperties.SetDescription(toggle, caption);
            toggle.IsToggled = value;
            toggle.Toggled += ToggleChanged;
            row.Add(toggle, 1);
            toggles.Add(row);
        }
    }

    private void SelectBadge(StreakBadge item)
    {
        selected = item;
        medal.Show(item.Days);
        bool unlocked = history.Earned.TryGetValue(item.Days, out var date);
        title.Text = unlocked ? item.Title : $"{item.Days}-day badge";
        body.Text = unlocked ? item.Message : $"Log food for {item.Days} consecutive days to earn this badge.";
        earned.Text = unlocked ? $"{item.Days} days · Earned {date:D}" : "Locked";
        foreach (var (days, button) in buttons)
        {
            bool current = item.Days == days;
            button.SetDynamicResource(BackgroundColorProperty, current ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, current ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, current ? button.Text + ", selected" : button.Text);
        }
        UpdateControls();
    }

    private void UpdateControls()
    {
        visible.IsEnabled = !saving;
        celebrate.IsEnabled = !saving && visible.IsToggled;
        confetti.IsEnabled = celebrate.IsEnabled && celebrate.IsToggled;
        replay.IsVisible = visible.IsToggled && celebrate.IsToggled &&
            history.Earned.ContainsKey(selected.Days) && StreakMedal.AllowsMotion;
        replay.IsEnabled = !saving;
    }

    private async void ToggleChanged(object? sender, ToggledEventArgs e)
    {
        if (saving) return;
        saving = true;
        medal.Stop();
        UpdateControls();
        var next = new StreakOptions(visible.IsToggled, celebrate.IsToggled, confetti.IsToggled);
        try
        {
            await Task.Run(() => diary.SaveStreakOptions(next));
            saved = next;
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException)
        {
            visible.IsToggled = saved.Visible;
            celebrate.IsToggled = saved.Celebrate;
            confetti.IsToggled = saved.Confetti;
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await DisplayAlertAsync("Diary streak", "We couldn’t save this change. Try again.", "OK");
        }
        finally
        {
            saving = false;
            UpdateControls();
        }
    }
}
