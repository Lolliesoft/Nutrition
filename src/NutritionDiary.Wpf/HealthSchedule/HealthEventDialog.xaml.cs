using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace NutritionDiary.Wpf;

internal sealed partial class HealthEventDialog : Window
{
    private sealed record Choice<T>(T Value, string Label);
    private readonly Store store;
    private readonly HealthEvent? original;
    private readonly string zoneId;
    private static readonly string[] QuarterHours = Enumerable.Range(0, 96)
        .Select(slot => new TimeOnly(slot / 4, (slot % 4) * 15).ToString("HH:mm", CultureInfo.InvariantCulture)).ToArray();
    internal long SavedId { get; private set; }

    internal HealthEventDialog(Window owner, Store store, DateOnly day, HealthEvent? item)
    {
        this.store = store;
        original = item;
        zoneId = item?.ZoneId ?? "";
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        Title = item is null ? "Add health event" : item.Repeat.Frequency == HealthRepeat.None ? "Edit health event" : "Edit health event series";

        var start = item?.Start ?? day.ToDateTime(new TimeOnly(9, 0));
        var end = item?.End ?? start.AddMinutes(30);
        EventTitle.Text = item?.Title ?? "";
        EventLocation.Text = item?.Location ?? "";
        EventNotes.Text = item?.Notes ?? "";
        StartDate.Language = EndDate.Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        StartDate.SelectedDate = start.Date;
        EndDate.SelectedDate = item?.AllDay == true ? end.Date.AddDays(-1) : end.Date;
        SetTimeOptions(StartTime, start);
        SetTimeOptions(EndTime, end);
        AllDay.IsChecked = item?.AllDay == true;
        UpdateTimeFields();

        var kinds = Enum.GetValues<HealthEventKind>().Select(kind => new Choice<HealthEventKind>(kind, HealthSchedule.KindLabel(kind))).ToArray();
        EventKind.ItemsSource = kinds;
        EventKind.SelectedItem = kinds.First(kind => kind.Value == (item?.Kind ?? HealthEventKind.Appointment));

        var frequencies = Enum.GetValues<HealthRepeat>().Select(repeat => new Choice<HealthRepeat>(repeat,
            repeat == HealthRepeat.None ? "Does not repeat" : repeat.ToString())).ToArray();
        RepeatBox.ItemsSource = frequencies;
        RepeatBox.SelectedItem = frequencies.First(frequency => frequency.Value == (item?.Repeat.Frequency ?? HealthRepeat.None));
        if (item is not null && store.LinkedCalendar(item.Uid) is not null)
        {
            RepeatBox.IsEnabled = false;
            RepeatBox.ToolTip = "Stop syncing this appointment in Calendar sync to set a repeat rule.";
            ToolTipService.SetShowOnDisabled(RepeatBox, true);
        }
        RepeatInterval.Text = (item?.Repeat.Interval ?? 1).ToString(CultureInfo.CurrentCulture);
        RepeatUntil.Text = item?.Repeat.Until is DateTime repeatEnd ? DateText(repeatEnd) : "";
        RepeatCount.Text = item?.Repeat.Count?.ToString(CultureInfo.CurrentCulture) ?? "";

        var alarms = new List<Choice<int?>>
        {
            new(null, "No reminder"), new(0, "At start"), new(5, "5 minutes before"), new(15, "15 minutes before"),
            new(30, "30 minutes before"), new(60, "1 hour before"), new(120, "2 hours before"),
            new(1440, "1 day before"), new(10080, "1 week before")
        };
        if (item?.ReminderMinutes is int lead && !alarms.Any(alarm => alarm.Value == lead))
            alarms.Add(new(lead, $"{lead:N0} minutes before"));
        ReminderBox.ItemsSource = alarms;
        ReminderBox.SelectedItem = alarms.First(alarm => alarm.Value == item?.ReminderMinutes);

        var labs = new[] { new Choice<long?>(null, "No linked result") }.Concat(store.AllLabResults().Select(lab =>
            new Choice<long?>(lab.Id, $"{lab.Date:d} · {lab.Test} · {lab.Result} {lab.Unit}".TrimEnd()))).ToArray();
        LabLink.ItemsSource = labs;
        LabLink.SelectedItem = labs.FirstOrDefault(lab => lab.Value == item?.LabResultId) ?? labs[0];
        Loaded += (_, _) => { EventTitle.Focus(); EventTitle.SelectAll(); };
    }

    private void AllDay_Changed(object sender, RoutedEventArgs e)
    {
        if (DateFormatNote is not null) UpdateTimeFields();
    }

    private void UpdateTimeFields()
    {
        bool timed = AllDay.IsChecked != true;
        StartTime.IsEnabled = EndTime.IsEnabled = timed;
        DateFormatNote.Text = timed ? "Select a time or type an exact time in 24-hour format."
            : "For an all-day event, the end date is included.";
        EditorTimeZone.Text = timed ? (zoneId.Length == 0 ? "Windows local time" : zoneId) : "";
    }

    private void Date_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not DatePicker { SelectedDate: DateTime next } picker) return;
        if (EditorStatus?.Text == DateError(picker)) EditorStatus.Text = "";
        if (picker == StartDate && EndDate is not null && e.RemovedItems.Count == 1 && e.RemovedItems[0] is DateTime previous &&
            EndDate.SelectedDate == previous)
            EndDate.SelectedDate = next;
    }

    private void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (sender is DatePicker picker) picker.SelectedDate = null;
        EditorStatus.Text = DateError((DatePicker)sender);
    }

    private string DateError(DatePicker picker) => picker == StartDate ? "Choose a valid start date." : "Choose a valid end date.";

    private void Repeat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RepeatLimits is null) return;
        bool repeats = RepeatBox.SelectedItem is Choice<HealthRepeat> { Value: not HealthRepeat.None };
        RepeatLimits.Visibility = repeats ? Visibility.Visible : Visibility.Collapsed;
        RepeatInterval.IsEnabled = repeats;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            bool allDay = AllDay.IsChecked == true;
            var startDay = SelectedDay(StartDate, "start");
            var endDay = SelectedDay(EndDate, "end");
            var start = startDay.ToDateTime(allDay ? TimeOnly.MinValue : ReadTime(StartTime.Text, "start"));
            var end = allDay ? endDay.AddDays(1).ToDateTime(TimeOnly.MinValue) : endDay.ToDateTime(ReadTime(EndTime.Text, "end"));
            var rule = ReadRepeat();
            var draft = new HealthEvent(original?.Id ?? 0, original?.Revision ?? 0,
                original?.Uid ?? Guid.NewGuid().ToString("N") + "@caloriecontext.local",
                EventTitle.Text, ((Choice<HealthEventKind>)EventKind.SelectedItem).Value, start, end, allDay,
                allDay ? "" : zoneId, EventLocation.Text, EventNotes.Text, rule,
                ((Choice<int?>)ReminderBox.SelectedItem).Value, ((Choice<long?>)LabLink.SelectedItem).Value);
            SavedId = store.SaveHealthEvent(draft, original);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ArgumentException || HealthRecordEdit.IsRecordError(ex))
        {
            EditorStatus.Text = ex.Message;
        }
    }

    private HealthRepeatRule ReadRepeat()
    {
        var repeat = ((Choice<HealthRepeat>)RepeatBox.SelectedItem).Value;
        if (repeat == HealthRepeat.None) return HealthRepeatRule.Once;
        if (!int.TryParse(RepeatInterval.Text, out int interval) || interval < 1)
            throw new ArgumentException("Enter a repeat interval of at least 1.");
        if (RepeatUntil.Text.Trim() is { Length: > 0 } through)
        {
            if (RepeatCount.Text.Trim().Length > 0) throw new ArgumentException("Choose a repeat through date or an occurrence count.");
            var date = HealthRecordEdit.Date(through);
            var limit = original?.Repeat.Until is DateTime prior && DateOnly.FromDateTime(prior) == date
                ? prior : date.ToDateTime(new TimeOnly(23, 59, 59));
            return new(repeat, interval, Until: limit);
        }
        if (RepeatCount.Text.Trim().Length == 0) return new(repeat, interval);
        if (!int.TryParse(RepeatCount.Text, out int count) || count < 1)
            throw new ArgumentException("Enter at least 1 occurrence.");
        return new(repeat, interval, Count: count);
    }

    private static string DateText(DateTime value) => ReportRange.Key(DateOnly.FromDateTime(value));
    private static string TimeText(DateTime value) => value.ToString(value.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture);

    private static void SetTimeOptions(ComboBox box, DateTime time)
    {
        string value = TimeText(time);
        box.ItemsSource = QuarterHours.Contains(value) ? QuarterHours : QuarterHours.Append(value).Order(StringComparer.Ordinal).ToArray();
        box.SelectedItem = value;
    }

    private static DateOnly SelectedDay(DatePicker picker, string label) =>
        picker.SelectedDate is DateTime date ? DateOnly.FromDateTime(date) : throw new ArgumentException($"Choose a valid {label} date.");

    private static TimeOnly ReadTime(string text, string label) =>
        TimeOnly.TryParseExact(text.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time : throw new ArgumentException($"Enter a valid {label} time in 24-hour HH:MM format.");
}
