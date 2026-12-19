using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

public partial class TargetTransferPage : ContentPage
{
    private readonly DiaryStore diary;
    private readonly Action<DateOnly> applied;
    private bool move;
    private int Weeks => Math.Max(1, Duration.SelectedIndex + 1);

    internal TargetTransferPage(DiaryStore diary, DateOnly from, Action<DateOnly> applied)
    {
        this.diary = diary;
        this.applied = applied;
        InitializeComponent();
        Duration.ItemsSource = Enumerable.Range(1, WeekPlanning.MaxWeeks)
            .Select(n => n == 1 ? "1 week" : $"{n} weeks").ToArray();
        Duration.SelectedIndex = 0;
        From.Date = from.ToDateTime(TimeOnly.MinValue);
        To.MinimumDate = diary.PlanDay().AddDays(1).ToDateTime(TimeOnly.MinValue);
        SuggestDestination();
        From.DateSelected += (_, _) => { SuggestDestination(); Update(); };
        Duration.SelectedIndexChanged += (_, _) => { SuggestDestination(); Update(); };
        To.DateSelected += (_, _) => Update();
        Update();
    }

    private void SuggestDestination()
    {
        if (From.Date is not DateTime start) return;
        var minimum = diary.PlanDay().AddDays(1);
        var day = DateOnly.FromDateTime(start);
        long blocks = Math.Max(Weeks, (minimum.DayNumber - day.DayNumber + 6) / 7);
        if (day.DayNumber + 7 * blocks <= DateOnly.MaxValue.DayNumber)
            To.Date = day.AddDays((int)(blocks * 7)).ToDateTime(TimeOnly.MinValue);
    }

    private void ModeClicked(object? sender, EventArgs args)
    {
        move = sender == Move;
        Update();
    }

    private void Update()
    {
        Error.IsVisible = false;
        foreach (var button in new[] { Copy, Move })
        {
            bool on = move == (button == Move);
            button.SetDynamicResource(Button.BackgroundColorProperty, on ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, on ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, button.Text + (on ? ", selected" : ""));
        }
        Explanation.Text = move ? "Move removes the original custom targets after review. Only future schedules can move." :
            "Copy keeps the original schedule and creates an independent copy.";
        Original.Text = RangeLabel(From.Date);
        Destination.Text = RangeLabel(To.Date);
        string RangeLabel(DateTime? date)
        {
            if (date == null) return "Choose a date";
            var first = DateOnly.FromDateTime(date.Value);
            return first.DayNumber + 7 * Weeks - 1 <= DateOnly.MaxValue.DayNumber
                ? new ReviewPeriod(first, first.AddDays(7 * Weeks - 1)).Label : "Select an earlier date";
        }
    }

    private async void PreviewClicked(object? sender, EventArgs args)
    {
        if (!Preview.IsEnabled || From.Date is not DateTime from || To.Date is not DateTime to) return;
        Preview.IsEnabled = Editor.IsEnabled = false;
        try
        {
            int weeks = Weeks;
            var destination = DateOnly.FromDateTime(to);
            var review = await Task.Run(() => diary.PreviewTargetTransfer(DateOnly.FromDateTime(from), destination, weeks, move));
            if (Navigation.NavigationStack.LastOrDefault() == this)
                await Navigation.PushAsync(new TargetReviewPage(diary, review, this, () => applied(destination)));
        }
        catch (Exception ex) when (ex is SqliteException or IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            Error.Text = ex is InvalidOperationException ? ex.Message : "Couldn’t preview the schedule. Check your dates.";
            Error.IsVisible = true;
        }
        finally { Preview.IsEnabled = Editor.IsEnabled = true; }
    }
}
