namespace CalorieContext.Mobile;

public partial class DiaryPage
{
    private bool loggedToday;
    internal bool ShowingStreakCelebration => StreakCelebrationHost?.IsVisible == true;

    // Only the current, visible day consumes a pending local badge. An Undo or
    // restored diary can invalidate the cue before this page is shown again.
    internal bool TryShowStreakCelebration()
    {
        var today = DailyNavigation.Today;
        if (!onScreen || IsWalkthroughActive || day != today || displayedDay != today || ShowingStreakCelebration)
            return false;
        if (diary.TakeStreakCelebration(today, displayedStreak, loggedToday) is not { } award)
            return false;

        var medal = new StreakMedal(56);
        medal.Show(award.Badge.Days);
        medal.Loaded += PlayOnce;
        void PlayOnce(object? sender, EventArgs args)
        {
            medal.Loaded -= PlayOnce;
            medal.Celebrate(award.Confetti);
        }
        var message = new Button
        {
            Text = $"{award.Badge.Title}\nView {award.Badge.Days}-day badge",
            Style = StyleFor("SecondaryButton"), FontSize = 14, LineBreakMode = LineBreakMode.WordWrap,
            Padding = new Thickness(4), AutomationId = "OpenEarnedBadge"
        };
        message.Clicked += StreakClicked;
        var hide = new Button { Text = "×", Style = StyleFor("SecondaryButton"), FontSize = 22,
            MinimumWidthRequest = 0, Padding = 0, AutomationId = "DismissEarnedBadge" };
        SemanticProperties.SetDescription(hide, "Dismiss celebration");
        hide.Clicked += (_, _) => DismissStreakCelebration();
        var row = new Grid { ColumnDefinitions = [new(new GridLength(80)), new(GridLength.Star), new(new GridLength(48))] };
        row.Add(medal);
        row.Add(message, 1);
        row.Add(hide, 2);
        var card = new Border { Content = row, StrokeThickness = 0, Padding = new Thickness(0, 4),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 } };
        card.SetDynamicResource(BackgroundColorProperty, "AccentSurface");
        StreakCelebrationHost.Add(card);
        StreakCelebrationHost.IsVisible = true;
        return true;
    }

    private void DismissStreakCelebration()
    {
        if (!ShowingStreakCelebration) return;
        StreakCelebrationHost.IsVisible = false;
        StreakCelebrationHost.Clear();
    }
}
