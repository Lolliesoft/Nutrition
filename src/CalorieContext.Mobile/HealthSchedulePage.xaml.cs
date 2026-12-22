using System.Text;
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
    public string ZoneCaption => Event.ZoneId;
    public bool ShowsTimeZone => !Event.AllDay && Event.ZoneId.Length > 0;
    public string EditDescription => $"Edit {Title}";
}

public partial class HealthSchedulePage : ContentPage
{
    private const int CalendarFileSizeLimit = 8 * 1024 * 1024;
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
        if (opening || !await PremiumAccess.RequireAsync(this, PremiumFeature.Health))
            return;
        opening = true;
        try { await Navigation.PushAsync(new HealthEventPage(diary, item)); }
        finally { opening = false; }
    }

    private async void ImportCalendarClicked(object? sender, EventArgs e)
    {
        if (opening || Platform.CurrentActivity is not MainActivity activity ||
            !await PremiumAccess.RequireAsync(this, PremiumFeature.Health))
            return;
        opening = true;
        try
        {
            using var document = await activity.PickCalendarAsync();
            if (document is null || !IsCurrentPage)
                return;
            var (name, preview) = await Task.Run(() =>
            {
                var (fileName, input) = AndroidFileDocument.Open(document, "Selected calendar");
                using var source = input;
                using var content = new MemoryStream();
                var buffer = new byte[16_384];
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    if (content.Length + read > CalendarFileSizeLimit)
                        throw new InvalidDataException("Choose a calendar file up to 8 MB.");
                    content.Write(buffer, 0, read);
                }
                content.Position = 0;
                using var reader = new StreamReader(content);
                return (fileName, diary.ReviewHealthCalendar(HealthCalendarFile.Read(reader, TimeZoneInfo.Local)));
            });
            if (IsCurrentPage)
                await Navigation.PushAsync(new HealthCalendarImportPage(diary, name, preview));
        }
        catch (Exception error) when (IsCalendarFileError(error))
        {
            if (IsCurrentPage)
                await DisplayAlertAsync("Calendar could not be opened", error is FormatException or InvalidDataException
                    ? error.Message : "Choose an accessible .ics calendar file and try again.", "OK");
        }
        finally { opening = false; }
    }

    private async void ExportCalendarClicked(object? sender, EventArgs e)
    {
        if (opening || Platform.CurrentActivity is not MainActivity activity)
            return;
        opening = true;
        try
        {
            var schedule = await Task.Run(diary.ReadHealthEvents);
            if (!IsCurrentPage)
                return;
            if (schedule.Count == 0)
            {
                await DisplayAlertAsync("Export schedule", "Add an event to export your schedule.", "OK");
                return;
            }
            using var contents = new MemoryStream();
            await Task.Run(() =>
            {
                using var writer = new StreamWriter(contents, new UTF8Encoding(false), leaveOpen: true);
                HealthCalendarFile.WriteSchedule(writer, schedule, TimeZoneInfo.Local, DateTimeOffset.UtcNow);
            });
            if (!IsCurrentPage)
                return;
            string name = $"CalorieContext-health-schedule-{DateTime.Today:yyyy-MM-dd}.ics";
            using var document = await activity.CreateCalendarDocumentAsync(name);
            if (document is null)
                return;
            await Task.Run(() => AndroidFileDocument.Save(document, contents));
            if (IsCurrentPage)
                await DisplayAlertAsync("Schedule exported",
                    $"{schedule.Count:N0} {(schedule.Count == 1 ? "event" : "events")} saved to the calendar file.", "OK");
        }
        catch (Exception error) when (IsCalendarFileError(error))
        {
            if (IsCurrentPage)
                await DisplayAlertAsync("Schedule could not be exported", error is InvalidDataException
                    ? error.Message : "Choose a writable location and try again.", "OK");
        }
        finally { opening = false; }
    }

    private bool IsCurrentPage => ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private static bool IsCalendarFileError(Exception error) => error is FormatException or IOException or InvalidDataException
        or UnauthorizedAccessException or SqliteException or Android.Content.ActivityNotFoundException
        or Java.IO.IOException or Java.Lang.SecurityException;
}
