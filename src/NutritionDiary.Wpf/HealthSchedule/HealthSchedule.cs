using System.Globalization;

namespace NutritionDiary.Wpf;

internal enum HealthEventKind { Appointment, LabTest, Imaging, Medication, Refill, FollowUp, Other }
internal enum HealthRepeat { None, Daily, Weekly, Monthly }
internal enum HealthScheduleView { Month, Week, Day, Upcoming, Reminders }

internal readonly record struct HealthRepeatRule(HealthRepeat Frequency, int Interval = 1, int? Count = null, DateTime? Until = null)
{
    internal static HealthRepeatRule Once => new(HealthRepeat.None);
}

internal sealed record HealthEvent(long Id, long Revision, string Uid, string Title, HealthEventKind Kind, DateTime Start,
    DateTime End, bool AllDay, string ZoneId, string Location, string Notes, HealthRepeatRule Repeat, int? ReminderMinutes,
    long? LabResultId);

internal sealed record HealthOccurrence(HealthEvent Event, DateTime SourceStart, DateTimeOffset StartAt, DateTimeOffset EndAt,
    DateTime LocalStart, DateTime LocalEnd)
{
    public string Title => Event.Title;
    public string KindLabel => HealthSchedule.KindLabel(Event.Kind);
    public string Location => Event.Location;
    public string DateLabel => FirstDate == LastDate ? $"{FirstDate:ddd, MMM d}" : $"{FirstDate:MMM d} – {LastDate:MMM d}";
    public string TimeLabel => Event.AllDay ? "All day" : $"{LocalStart:t} – {LocalEnd:t}";
    internal string Key => HealthSchedule.Key(SourceStart);
    internal DateOnly FirstDate => DateOnly.FromDateTime(LocalStart);
    internal DateOnly LastDate => DateOnly.FromDateTime(
        LocalEnd > LocalStart && LocalEnd.TimeOfDay == TimeSpan.Zero ? LocalEnd.AddTicks(-1) : LocalEnd);
}

internal sealed record HealthReminderState(long EventId, string Occurrence, bool Dismissed, DateTimeOffset? SnoozedUntil);

internal static class HealthSchedule
{
    internal const int MaximumReminderMinutes = 30 * 24 * 60;
    internal const int ReminderHistoryDays = 7;
    private const string Timestamp = "yyyy-MM-dd'T'HH:mm:ss";

    internal static string Key(DateTime time) => time.ToString(Timestamp, CultureInfo.InvariantCulture);
    internal static DateTime ReadKey(string value) => DateTime.ParseExact(value, Timestamp, CultureInfo.InvariantCulture);
    internal static DateOnly MoveDate(DateOnly date, int days) =>
        DateOnly.FromDayNumber((int)Math.Clamp((long)date.DayNumber + days, 0, DateOnly.MaxValue.DayNumber));
    internal static DateOnly MoveMonth(DateOnly date, int months) =>
        date.AddMonths((int)Math.Clamp((long)months, -(date.Year - 1) * 12 - date.Month + 1, (9999 - date.Year) * 12 + 12 - date.Month));

    internal static string KindLabel(HealthEventKind kind) => kind switch
    {
        HealthEventKind.LabTest => "Lab test",
        HealthEventKind.Refill => "Medication refill",
        HealthEventKind.FollowUp => "Follow-up",
        _ => kind.ToString()
    };

    internal static TimeZoneInfo? Zone(string id, TimeZoneInfo local)
    {
        if (id.Length == 0 || id.Equals(local.Id, StringComparison.OrdinalIgnoreCase)) return local;
        if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Utc;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return zone;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId) &&
            TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out zone)) return zone;
        return TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windowsId) &&
            TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out zone) ? zone : null;
    }

    internal static DateTimeOffset? Moment(DateTime clock, TimeZoneInfo zone)
    {
        clock = DateTime.SpecifyKind(clock, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(clock)) return null;
        var offset = zone.IsAmbiguousTime(clock) ? zone.GetAmbiguousTimeOffsets(clock).Max() : zone.GetUtcOffset(clock);
        long utcTicks = clock.Ticks - offset.Ticks;
        return utcTicks >= DateTime.MinValue.Ticks && utcTicks <= DateTime.MaxValue.Ticks ? new(clock, offset) : null;
    }

    internal static ReportRange Range(HealthScheduleView view, DateOnly anchor, DateOnly today, DayOfWeek weekStart)
    {
        if (view == HealthScheduleView.Upcoming) return new(today, MoveDate(today, 29));
        if (view == HealthScheduleView.Month)
            return new(new DateOnly(anchor.Year, anchor.Month, 1),
                new DateOnly(anchor.Year, anchor.Month, DateTime.DaysInMonth(anchor.Year, anchor.Month)));
        if (view != HealthScheduleView.Week) return new(anchor, anchor);
        int offset = ((int)anchor.DayOfWeek - (int)weekStart + 7) % 7;
        return new(MoveDate(anchor, -offset), MoveDate(anchor, 6 - offset));
    }

    internal static HealthOccurrence[] Occurrences(IEnumerable<HealthEvent> events, ReportRange range, TimeZoneInfo local) =>
        events.SelectMany(item => Occurrences(item, range, local)).OrderBy(row => row.LocalStart)
            .ThenByDescending(row => row.Event.AllDay).ThenBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private static IEnumerable<HealthOccurrence> Occurrences(HealthEvent item, ReportRange range, TimeZoneInfo local)
    {
        var zone = Zone(item.ZoneId, local);
        if (zone is null) yield break;
        var duration = item.End - item.Start;
        // Imported events may be on the other side of the date line; long events can also start before the view.
        int overlapDays = (int)Math.Ceiling(duration.TotalDays) + 2;
        var first = MoveDate(range.Start, -overlapDays);
        var last = MoveDate(range.End, 2);
        int count = 0;
        foreach (var start in Starts(item, first, last))
        {
            if (Moment(start, zone) is not DateTimeOffset instant) continue;
            if (++count > item.Repeat.Count) yield break;
            if (DateOnly.FromDateTime(start) < first || start.Ticks > DateTime.MaxValue.Ticks - duration.Ticks) continue;
            var end = start.Add(duration);
            var localStart = item.AllDay ? start : TimeZoneInfo.ConvertTime(instant, local).DateTime;
            var endAt = Moment(end, zone);
            if (endAt is not DateTimeOffset validEnd || validEnd < instant)
            {
                if (instant.UtcTicks > DateTime.MaxValue.Ticks - duration.Ticks) continue;
                endAt = instant.ToUniversalTime().Add(duration);
            }
            DateTimeOffset endInstant = endAt.Value;
            var localEnd = item.AllDay ? end : TimeZoneInfo.ConvertTime(endInstant, local).DateTime;
            var row = new HealthOccurrence(item, start, instant, endInstant, localStart, localEnd);
            if (row.FirstDate <= range.End && row.LastDate >= range.Start) yield return row;
        }
    }

    private static IEnumerable<DateTime> Starts(HealthEvent item, DateOnly first, DateOnly last)
    {
        var rule = item.Repeat;
        var initial = DateOnly.FromDateTime(item.Start);
        if (rule.Frequency == HealthRepeat.None)
        {
            if (initial <= last) yield return item.Start;
            yield break;
        }

        if (rule.Frequency == HealthRepeat.Monthly)
        {
            int anchor = (initial.Year - 1) * 12 + initial.Month - 1;
            int wanted = (first.Year - 1) * 12 + first.Month - 1;
            int end = (last.Year - 1) * 12 + last.Month - 1;
            int firstIndex = rule.Count is null ? Math.Max(0, (wanted - anchor) / rule.Interval) : 0;
            for (long monthIndex = anchor + (long)firstIndex * rule.Interval; monthIndex <= end; monthIndex += rule.Interval)
            {
                int year = (int)(monthIndex / 12) + 1, month = (int)(monthIndex % 12) + 1;
                if (initial.Day > DateTime.DaysInMonth(year, month)) continue;
                var date = new DateOnly(year, month, initial.Day);
                var instant = date.ToDateTime(TimeOnly.FromDateTime(item.Start));
                if (date > last || instant > rule.Until) yield break;
                yield return instant;
            }
            yield break;
        }

        long step = rule.Interval * (rule.Frequency == HealthRepeat.Weekly ? 7L : 1L);
        long index = rule.Count is null ? Math.Max(0, (first.DayNumber - initial.DayNumber) / step) : 0;
        for (long day = initial.DayNumber + index * step; day <= last.DayNumber; day += step)
        {
            var instant = DateOnly.FromDayNumber((int)day).ToDateTime(TimeOnly.FromDateTime(item.Start));
            if (instant > rule.Until) yield break;
            yield return instant;
        }
    }

    internal static HealthOccurrence[] Due(IEnumerable<HealthEvent> events, IEnumerable<HealthReminderState> states,
        DateTimeOffset now, TimeZoneInfo local)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, local).DateTime);
        var floor = MoveDate(today, -ReminderHistoryDays);
        var byOccurrence = states.ToDictionary(state => (state.EventId, state.Occurrence));
        var due = new List<HealthOccurrence>();
        foreach (var item in events)
        {
            if (item.ReminderMinutes is not int lead) continue;
            var latestStart = now.AddMinutes(lead);
            var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(latestStart, local).DateTime);
            var eligible = Occurrences(item, new(floor, last), local)
                .Where(row => row.StartAt <= latestStart && row.FirstDate >= floor).ToArray();
            var next = eligible.FirstOrDefault(row => row.StartAt >= now) ?? eligible.LastOrDefault();
            if (next is null) continue;
            if (byOccurrence.TryGetValue((item.Id, next.Key), out var state) && (state.Dismissed || state.SnoozedUntil > now)) continue;
            due.Add(next);
        }
        return due.OrderBy(row => row.StartAt).ToArray();
    }
}
