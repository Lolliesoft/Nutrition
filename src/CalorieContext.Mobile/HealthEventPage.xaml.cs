using Microsoft.Data.Sqlite;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

public partial class HealthEventPage : ContentPage
{
    private static readonly HealthEventKind[] EventKinds = Enum.GetValues<HealthEventKind>();
    private static readonly HealthRepeat[] RepeatOptions = Enum.GetValues<HealthRepeat>();
    private static readonly int?[] DefaultReminderOptions = [null, 0, 15, 60, 1440];
    private readonly DiaryStore diary;
    private readonly HealthEvent? item;
    private readonly int?[] reminderOptions;
    private bool saving;

    internal HealthEventPage(DiaryStore diary, HealthEvent? item)
    {
        this.diary = diary;
        this.item = item;
        reminderOptions = DefaultReminderOptions.Append(item?.ReminderMinutes).Distinct().Order().ToArray();
        InitializeComponent();
        EventTitle.MaxLength = DiaryStore.HealthEventTitleLimit;
        Location.MaxLength = DiaryStore.HealthEventLocationLimit;
        Notes.MaxLength = DiaryStore.HealthEventNotesLimit;
        EventKind.ItemsSource = EventKinds.Select(HealthSchedule.KindLabel).ToArray();
        Repeat.ItemsSource = RepeatOptions.Select(value => value == HealthRepeat.None ? "Does not repeat" : value.ToString()).ToArray();
        Reminder.ItemsSource = reminderOptions.Select(HealthScheduleAgenda.ReminderLabel).ToArray();
        EventKind.SelectedIndex = Array.IndexOf(EventKinds, item?.Kind ?? HealthEventKind.Appointment);
        Repeat.SelectedIndex = Array.IndexOf(RepeatOptions, item?.Repeat.Frequency ?? HealthRepeat.None);
        Reminder.SelectedIndex = Array.IndexOf(reminderOptions, item?.ReminderMinutes);
        if (item is not null && item.Start.Date < EventDate.MinimumDate)
            EventDate.MinimumDate = item.Start.Date;
        if (item is not null && item.Start.Date > EventDate.MaximumDate)
            EventDate.MaximumDate = item.Start.Date;
        EventDate.Date = item?.Start.Date ?? DateTime.Today;
        var nextHour = DateTime.Now.AddHours(1);
        StartTime.Time = item?.Start.TimeOfDay ?? TimeSpan.FromHours(nextHour.Hour);
        if (item is null)
        {
            EventDate.Date = nextHour.Date;
            return;
        }

        Title = "Edit event";
        DeleteEvent.IsVisible = true;
        EventTitle.Text = item.Title;
        AllDay.IsToggled = item.AllDay;
        Location.Text = item.Location;
        Notes.Text = item.Notes;
    }

    private void AllDayToggled(object? sender, ToggledEventArgs e) => TimeField.IsVisible = !e.Value;
    private void ReminderChanged(object? sender, EventArgs e) => ReminderNote.IsVisible = Reminder.SelectedIndex > 0;

    private async void SaveClicked(object? sender, EventArgs e)
    {
        if (saving)
            return;
        if (string.IsNullOrWhiteSpace(EventTitle.Text))
        {
            ShowError("Enter an event title.");
            return;
        }
        if (EventDate.Date is not DateTime date || (!AllDay.IsToggled && StartTime.Time is null) ||
            EventKind.SelectedIndex < 0 || Repeat.SelectedIndex < 0 || Reminder.SelectedIndex < 0)
        {
            ShowError("Choose a date, time, type, and repeat setting.");
            return;
        }
        bool allDay = AllDay.IsToggled;
        var start = date.Date.Add(allDay ? TimeSpan.Zero : StartTime.Time.GetValueOrDefault());
        var duration = item is not null && item.AllDay == allDay
            ? item.End - item.Start : TimeSpan.FromHours(allDay ? 24 : 1);
        string zoneId = item?.ZoneId ?? TimeZoneInfo.Local.Id;
        if (start.Ticks > DateTime.MaxValue.Ticks - duration.Ticks ||
            HealthSchedule.Zone(zoneId, TimeZoneInfo.Local) is not { } zone || HealthSchedule.Moment(start, zone) is null)
        {
            ShowError("Choose a time that exists in the event’s time zone.");
            return;
        }

        var frequency = RepeatOptions[Repeat.SelectedIndex];
        var rule = item is not null && item.Repeat.Frequency == frequency ? item.Repeat : new HealthRepeatRule(frequency);
        if (rule.Until < start)
        {
            ShowError("Choose a start within the saved repeat dates.");
            return;
        }
        var scheduled = new HealthEvent(item?.Id ?? 0, item?.Revision ?? 0, item?.Uid ?? Guid.NewGuid().ToString("N"),
            EventTitle.Text, EventKinds[EventKind.SelectedIndex], start, start.Add(duration),
            allDay, zoneId, Location.Text ?? "", Notes.Text ?? "", rule, reminderOptions[Reminder.SelectedIndex], LabResultId: null);
        SetSaving(true);
        try
        {
            await Task.Run(() => diary.SaveHealthEvent(scheduled));
            bool notifications = scheduled.ReminderMinutes is null || await HealthReminders.RequestAccessAsync();
            await HealthReminders.RefreshAsync();
            if (!notifications)
                await DisplayAlertAsync("Event saved", "Enable CalorieContext notifications in Android Settings to receive reminders.", "OK");
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(error is InvalidDataException ? error.Message : "The event could not be saved. Try again.");
        }
        finally { SetSaving(false); }
    }

    private async void DeleteClicked(object? sender, EventArgs e)
    {
        if (saving || item is null)
            return;
        SetSaving(true);
        try
        {
            string action = item.Repeat.Frequency == HealthRepeat.None ? "Delete this event?" : "Delete the entire repeating series?";
            if (!await DisplayAlertAsync("Delete event", action, "Delete", "Cancel"))
                return;
            await Task.Run(() => diary.DeleteHealthEvent(item));
            await HealthReminders.RefreshAsync();
            await Navigation.PopAsync();
        }
        catch (Exception error) when (error is SqliteException or InvalidDataException)
        {
            ShowError(error is InvalidDataException ? error.Message : "The event could not be deleted. Try again.");
        }
        finally { SetSaving(false); }
    }

    private void SetSaving(bool busy)
    {
        saving = busy;
        SaveEvent.IsEnabled = DeleteEvent.IsEnabled = !busy;
        if (busy)
            EventError.IsVisible = false;
    }

    private void ShowError(string text)
    {
        EventError.Text = text;
        EventError.IsVisible = true;
    }
}
