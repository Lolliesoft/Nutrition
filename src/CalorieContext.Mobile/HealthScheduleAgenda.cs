using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

internal static class HealthScheduleAgenda
{
    internal static HealthOccurrence[] OccurrencesAhead(HealthEvent item, DateTimeOffset now, TimeZoneInfo local,
        bool includeEndingAtStart = false)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, local).DateTime);
        var start = HealthSchedule.MoveDate(DateOnly.FromDateTime(item.Start), -2);
        var first = start > today ? start : today;
        // A monthly series can skip a month if the chosen day is absent, and a DST gap can skip a time.
        int lookAheadMonths = item.Repeat.Frequency == HealthRepeat.Monthly ? 3 * item.Repeat.Interval + 1 : 6;
        return HealthSchedule.Occurrences([item], new(first, HealthSchedule.MoveMonth(first, lookAheadMonths)), local)
            .Where(occurrence => includeEndingAtStart ? occurrence.EndAt >= now : occurrence.EndAt > now).ToArray();
    }

    internal static string ReminderLabel(int? minutes) => minutes switch
    {
        null => "No reminder",
        0 => "At event time",
        60 => "1 hour before",
        1440 => "1 day before",
        _ => $"{minutes:N0} minutes before"
    };
}
