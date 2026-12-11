using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthScheduleWindow : Window
{
    private sealed record ViewOption(HealthScheduleView View, string Label);
    private static readonly ViewOption[] Views =
        Enum.GetValues<HealthScheduleView>().Select(value => new ViewOption(value, value.ToString())).ToArray();
    private readonly Store store;
    private readonly DispatcherTimer reminderTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private HealthOccurrence[] visibleEvents = [];
    private List<HealthEvent> events = [];
    private ReportRange range;
    private bool changingDate;
    private bool ready;

    internal HealthScheduleWindow(Window owner, Store store, DateOnly date, HealthScheduleView view = HealthScheduleView.Month)
    {
        this.store = store;
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        ViewBox.ItemsSource = Views;
        ViewBox.SelectedItem = Views.First(item => item.View == view);
        ScheduleCalendar.SelectedDate = ScheduleCalendar.DisplayDate = date.ToDateTime(TimeOnly.MinValue);
        reminderTimer.Tick += Reminders_Tick;
    }

    private HealthScheduleView View => (ViewBox.SelectedItem as ViewOption)?.View ?? HealthScheduleView.Month;
    private DateOnly SelectedDate
    {
        get
        {
            var displayed = ScheduleCalendar.DisplayDate;
            var selected = ScheduleCalendar.SelectedDate ?? displayed;
            return DateOnly.FromDateTime(View == HealthScheduleView.Month &&
                (selected.Year != displayed.Year || selected.Month != displayed.Month) ? displayed : selected);
        }
    }
    private HealthOccurrence? SelectedEvent => EventGrid.SelectedItem as HealthOccurrence;

    private void Schedule_Loaded(object sender, RoutedEventArgs e)
    {
        if (ready) return;
        ready = true;
        RunSchedule(Refresh);
        reminderTimer.Start();
        ViewBox.Focus();
    }

    protected override void OnClosed(EventArgs e)
    {
        reminderTimer.Stop();
        reminderTimer.Tick -= Reminders_Tick;
        ready = false;
        base.OnClosed(e);
    }

    private void Reminders_Tick(object? sender, EventArgs e)
    {
        if (View == HealthScheduleView.Reminders) RunSchedule(Refresh);
    }

    private void View_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        RunSchedule(Refresh);
    }

    private void CalendarSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || changingDate || ScheduleCalendar.SelectedDate is not DateTime date) return;
        if (View is HealthScheduleView.Upcoming or HealthScheduleView.Reminders)
            ViewBox.SelectedItem = Views.First(item => item.View == HealthScheduleView.Day);
        else SelectDate(DateOnly.FromDateTime(date));
    }

    private void CalendarDisplay_Changed(object? sender, CalendarDateChangedEventArgs e)
    {
        if (ready && !changingDate) RunSchedule(Refresh);
    }

    private void Today_Click(object sender, RoutedEventArgs e) => SelectDate(DateOnly.FromDateTime(DateTime.Today));

    private void MovePeriod_Click(object sender, RoutedEventArgs e)
    {
        int direction = sender == BackPeriod ? -1 : 1;
        DateOnly current = View == HealthScheduleView.Month ? DateOnly.FromDateTime(ScheduleCalendar.DisplayDate) : SelectedDate;
        var date = View switch
        {
            HealthScheduleView.Month => HealthSchedule.MoveMonth(current, direction),
            HealthScheduleView.Week => HealthSchedule.MoveDate(current, 7 * direction),
            _ => HealthSchedule.MoveDate(current, direction)
        };
        SelectDate(date);
    }

    private void SelectDate(DateOnly date)
    {
        changingDate = true;
        try { ScheduleCalendar.SelectedDate = ScheduleCalendar.DisplayDate = date.ToDateTime(TimeOnly.MinValue); }
        finally { changingDate = false; }
        RunSchedule(Refresh);
    }

    private void Refresh() => RefreshView();

    private void RefreshView(long? selectId = null)
    {
        var prior = SelectedEvent;
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.Date);
        var view = View;
        bool reminders = view == HealthScheduleView.Reminders;
        events = store.HealthEvents();
        var anchor = view == HealthScheduleView.Month ? DateOnly.FromDateTime(ScheduleCalendar.DisplayDate) : SelectedDate;
        range = HealthSchedule.Range(view, anchor, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
        var rows = reminders
            ? HealthSchedule.Due(events, store.HealthReminderStates(HealthSchedule.MoveDate(today, -HealthSchedule.ReminderHistoryDays - 2)), now, TimeZoneInfo.Local)
            : HealthSchedule.Occurrences(events, range, TimeZoneInfo.Local);
        bool changed = !visibleEvents.SequenceEqual(rows);
        visibleEvents = rows;
        ExportCalendar.IsEnabled = !reminders && visibleEvents.Length != 0;
        ExportSchedule.IsEnabled = events.Count != 0;
        BackPeriod.IsEnabled = NextPeriod.IsEnabled = view is HealthScheduleView.Day or HealthScheduleView.Week or HealthScheduleView.Month;
        SnoozeReminder.Visibility = DismissReminder.Visibility = reminders ? Visibility.Visible : Visibility.Collapsed;
        SchedulePeriod.Text = view switch
        {
            HealthScheduleView.Month => anchor.ToString("MMMM yyyy"),
            HealthScheduleView.Day => anchor.ToString("dddd, MMMM d, yyyy"),
            HealthScheduleView.Reminders => "Due reminders",
            _ => range.Label
        };
        AgendaStatus.Text = reminders ? visibleEvents.Length == 0 ? "No reminders are due." : Count(visibleEvents.Length, "reminder") + " due"
            : visibleEvents.Length == 0 ? "No events in this view." : Count(visibleEvents.Length, "event");
        if (changed) EventGrid.ItemsSource = visibleEvents;
        if (changed || selectId.HasValue)
        {
            EventGrid.SelectedItem = selectId is long id ? visibleEvents.FirstOrDefault(row => row.Event.Id == id)
                : prior is not null ? visibleEvents.FirstOrDefault(row => row.Event.Id == prior.Event.Id && row.Key == prior.Key)
                : null;
            if (EventGrid.SelectedItem is { } selected) EventGrid.ScrollIntoView(selected);
        }
        UpdateEventActions();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MarkCalendarDays());
    }

    private void MarkCalendarDays()
    {
        if (!ready) return;
        DateOnly month = DateOnly.FromDateTime(ScheduleCalendar.DisplayDate);
        var span = HealthSchedule.Range(HealthScheduleView.Month, month, month, DayOfWeek.Sunday);
        var days = new ReportRange(HealthSchedule.MoveDate(span.Start, -7), HealthSchedule.MoveDate(span.End, 14));
        var rows = HealthSchedule.Occurrences(events, days, TimeZoneInfo.Local);
        void Mark(DependencyObject element)
        {
            if (element is CalendarDayButton { DataContext: DateTime date } button)
            {
                DateOnly day = DateOnly.FromDateTime(date);
                int count = rows.Count(row => row.FirstDate <= day && row.LastDate >= day);
                button.FontWeight = count > 0 ? FontWeights.Bold : FontWeights.Normal;
                button.ToolTip = count > 0 ? Count(count, "event") : null;
                AutomationProperties.SetHelpText(button, count > 0 ? Count(count, "event") : "");
                return;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) Mark(VisualTreeHelper.GetChild(element, i));
        }
        Mark(ScheduleCalendar);
    }

    private void Event_Changed(object sender, SelectionChangedEventArgs e) => UpdateEventActions();

    private void UpdateEventActions()
    {
        var row = SelectedEvent;
        bool repeats = row is not null && row.Event.Repeat.Frequency != HealthRepeat.None;
        EditEvent.Content = repeats ? "_Edit series…" : "_Edit event…";
        RemoveEvent.Content = repeats ? "_Remove series…" : "_Remove event…";
        EditEvent.IsEnabled = RemoveEvent.IsEnabled = SnoozeReminder.IsEnabled = DismissReminder.IsEnabled = row is not null;
        OpenLab.IsEnabled = row?.Event.LabResultId is not null;
        EventDetail.Text = row?.Event.Notes ?? "";
        EventDetailPane.Visibility = EventDetail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Edit(null);
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEvent is HealthOccurrence entry) Edit(entry.Event);
    }

    private void Edit(HealthEvent? item) => RunSchedule(() =>
    {
        var dialog = new HealthEventDialog(this, store, SelectedDate, item);
        if (dialog.ShowDialog() != true) return;
        RefreshView(dialog.SavedId);
        ScheduleStatus.Text = "Health event saved.";
    });

    private void Remove_Click(object sender, RoutedEventArgs e) => RemoveSelectedEvent();

    private void EventGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || e.KeyboardDevice.Modifiers != ModifierKeys.None || SelectedEvent is null) return;
        e.Handled = true;
        if (!e.IsRepeat) RemoveSelectedEvent();
    }

    private void RemoveSelectedEvent()
    {
        if (SelectedEvent is not HealthOccurrence row) return;
        RunSchedule(() =>
        {
            string subject = row.Event.Repeat.Frequency == HealthRepeat.None ? "the event" : "the entire series";
            string message = $"Remove {subject} “{row.Title}”?";
            if (store.LinkedCalendar(row.Event.Uid) is CalendarProvider provider)
                message += $"\n\nSync will also remove any linked copy in {CalendarSyncWindow.ProviderLabel(provider)}.";
            if (MessageBox.Show(this, message, "Health schedule", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            store.RemoveHealthEvent(row.Event);
            Refresh();
            ScheduleStatus.Text = "Health event removed.";
        });
    }

    private void CalendarSync_Click(object sender, RoutedEventArgs e) => RunSchedule(() =>
    {
        new CalendarSyncWindow(this, store, SelectedEvent?.Event).ShowDialog();
        Refresh();
    });

    private void OpenLab_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEvent?.Event.LabResultId is not long id) return;
        RunSchedule(() =>
        {
            if (store.AllLabResults().FirstOrDefault(lab => lab.Id == id) is LabResult result)
                new HealthRecordsWindow(this, store, result.Date, result).ShowDialog();
            else ScheduleStatus.Text = "The linked lab result was removed.";
            Refresh();
        });
    }

    private void Snooze_Click(object sender, RoutedEventArgs e) => SetReminder(dismiss: false);
    private void Dismiss_Click(object sender, RoutedEventArgs e) => SetReminder(dismiss: true);

    private void SetReminder(bool dismiss)
    {
        if (View != HealthScheduleView.Reminders || SelectedEvent is not HealthOccurrence row) return;
        RunSchedule(() =>
        {
            store.SetHealthReminder(row, dismiss, dismiss ? null : DateTimeOffset.UtcNow.AddMinutes(10));
            Refresh();
            ScheduleStatus.Text = dismiss ? "Reminder dismissed." : "Reminder snoozed for 10 minutes.";
        });
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import iCalendar file", Filter = "iCalendar file (*.ics)|*.ics" };
        if (dialog.ShowDialog(this) != true) return;
        RunSchedule(() =>
        {
            using var reader = File.OpenText(dialog.FileName);
            var import = HealthCalendarFile.Read(reader, TimeZoneInfo.Local);
            if (import.Events.Count == 0)
            {
                ScheduleStatus.Text = import.Skipped == 0 ? "The calendar has no events." : "The calendar has no supported events.";
                return;
            }
            string skipped = import.Skipped == 0 ? "" : $"\n{Count(import.Skipped, "event")} will be skipped.";
            if (MessageBox.Show(this, $"Import {Count(import.Events.Count, "event")} into the health schedule?{skipped}",
                "Import calendar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            int added = store.ImportHealthEvents(import.Events);
            Refresh();
            ScheduleStatus.Text = $"{Count(added, "event")} added · {import.Events.Count - added:N0} already present · {import.Skipped:N0} skipped";
        });
    }

    private void Export_Click(object sender, RoutedEventArgs e) => RunSchedule(() =>
    {
        if (visibleEvents.Length == 0 || View == HealthScheduleView.Reminders) return;
        var visible = visibleEvents;
        ExportCalendarFile("Export visible events as iCalendar", ReportRange.Key(range.Start), visible.Length,
            writer => HealthCalendarFile.Write(writer, visible, DateTimeOffset.UtcNow));
    });

    private void ExportSchedule_Click(object sender, RoutedEventArgs e) => RunSchedule(() =>
    {
        var schedule = store.HealthEvents();
        if (schedule.Count == 0) return;
        ExportCalendarFile("Export Health Schedule as iCalendar", ReportRange.Key(DateOnly.FromDateTime(DateTime.Today)), schedule.Count,
            writer => HealthCalendarFile.WriteSchedule(writer, schedule, TimeZoneInfo.Local, DateTimeOffset.UtcNow));
    });

    private void ExportCalendarFile(string title, string date, int count, Action<TextWriter> write)
    {
        var dialog = new SaveFileDialog
        {
            Title = title, Filter = "iCalendar file (*.ics)|*.ics", DefaultExt = ".ics",
            FileName = $"CalorieContext-health-schedule-{date}.ics"
        };
        if (dialog.ShowDialog(this) != true) return;
        ReportExport.SaveFile(dialog.FileName, stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            write(writer);
        });
        ScheduleStatus.Text = $"{Count(count, "event")} exported to iCalendar.";
    }

    private void RunSchedule(Action action)
    {
        try { action(); }
        catch (Exception ex) when (HealthRecordEdit.IsRecordError(ex) || ex is ArgumentException or FormatException)
        {
            ScheduleStatus.Text = ex.Message;
        }
    }

    private static string Count(int count, string name) => $"{count:N0} {name}{(count == 1 ? "" : "s")}";
}
