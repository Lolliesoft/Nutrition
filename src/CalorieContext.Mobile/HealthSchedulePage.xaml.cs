using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

internal sealed record ScheduledEventRow(HealthEvent Event, HealthOccurrence? Next)
{
    public string Title => Event.Title;
    public string When => $"{Next?.LocalStart ?? Event.Start:ddd, MMM d, yyyy} · " +
        (Event.AllDay ? "All day" : $"{Next?.LocalStart ?? Event.Start:t}");
    public string Details => string.Join(" · ", new[]
    {
        HealthSchedule.KindLabel(Event.Kind),
        Event.Repeat.Frequency == HealthRepeat.None ? null : Event.Repeat.Frequency.ToString(),
        Event.ReminderMinutes is null ? null : HealthScheduleAgenda.ReminderLabel(Event.ReminderMinutes)
    }.OfType<string>());
    public string Location => Event.Location;
    public bool HasLocation => Location.Length > 0;
    public string EditDescription => $"Edit {Title}";
}

public partial class HealthSchedulePage : ContentPage
{
    private readonly DiaryStore diary;
    private ScheduledEventRow[]? rows;
    private bool allEvents;
    private bool opening;
    private int loadVersion;

    internal HealthSchedulePage(DiaryStore diary)
    {
        this.diary = diary;
        InitializeComponent();
        UpdateTabButtons();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        int version = ++loadVersion;
        try
        {
            var result = await Task.Run(() =>
            {
                var now = DateTimeOffset.UtcNow;
                var local = TimeZoneInfo.Local;
                return diary.ReadHealthEvents()
                    .Select(item => new ScheduledEventRow(item, HealthScheduleAgenda.OccurrencesAhead(item, now, local).FirstOrDefault()))
                    .OrderBy(row => row.Next?.StartAt ?? DateTimeOffset.MaxValue)
                    .ThenByDescending(row => row.Event.Start).ToArray();
            });
            if (version == loadVersion)
            {
                rows = result;
                ShowRows();
            }
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            if (version == loadVersion)
            {
                rows = null;
                Events.ItemsSource = null;
                ScheduleStatus.Text = "The schedule could not load. Reopen it to try again.";
            }
        }
    }

    protected override void OnDisappearing()
    {
        loadVersion++;
        base.OnDisappearing();
    }

    private void UpcomingClicked(object? sender, EventArgs e) => SelectTab(false);
    private void AllClicked(object? sender, EventArgs e) => SelectTab(true);

    private void SelectTab(bool all)
    {
        allEvents = all;
        UpdateTabButtons();
        ShowRows();
    }

    private void UpdateTabButtons()
    {
        SetTab(UpcomingButton, !allEvents);
        SetTab(AllButton, allEvents);

        static void SetTab(Button button, bool selected)
        {
            button.SetDynamicResource(BackgroundColorProperty, selected ? "Accent" : "AccentSurface");
            button.SetDynamicResource(Button.TextColorProperty, selected ? "AccentText" : "Accent");
            SemanticProperties.SetDescription(button, selected ? $"{button.Text}, selected" : button.Text);
        }
    }

    private void ShowRows()
    {
        if (rows is null)
            return;
        Events.ItemsSource = allEvents ? rows : rows.Where(row => row.Next is not null).ToArray();
        ScheduleStatus.Text = allEvents ? "No events scheduled." : "No upcoming events.";
    }

    private async void AddClicked(object? sender, EventArgs e) => await OpenEditorAsync(null);

    private async void EditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: ScheduledEventRow row })
            await OpenEditorAsync(row.Event);
    }

    private async Task OpenEditorAsync(HealthEvent? item)
    {
        if (opening)
            return;
        opening = true;
        try { await Navigation.PushAsync(new HealthEventPage(diary, item)); }
        finally { opening = false; }
    }
}
