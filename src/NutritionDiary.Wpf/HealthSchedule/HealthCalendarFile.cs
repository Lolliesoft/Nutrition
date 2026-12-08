using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace NutritionDiary.Wpf;

internal sealed record CalendarImportEvent(HealthEvent Event, string? SeriesUid);
internal sealed record HealthCalendarImport(IReadOnlyList<CalendarImportEvent> Events, int Skipped);

internal static class HealthCalendarFile
{
    private const string DayFormat = "yyyyMMdd";
    private const string TimeFormat = "yyyyMMdd'T'HHmmss";
    // Existing calendar exports use these values to identify recurring appointments.
    private const string SeriesUid = "X-CALORIESOFT-SERIES-UID";
    private const string OccurrenceUidSuffix = "@caloriesoft.local";

    private sealed record Property(string Name, string[] Parameters, string Value)
    {
        internal string? Parameter(string name) => Parameters.FirstOrDefault(p => p.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            ?[(name.Length + 1)..].Trim('"');
    }

    private sealed record Component(List<Property> Fields, List<List<Property>> Alarms)
    {
        internal Property? Field(string name) => Fields.FirstOrDefault(field => field.Name == name);
        internal string? Value(string name) => Field(name)?.Value;
        internal string Uid => Unescape(Value("UID") ?? "");
    }

    private readonly record struct CalendarTime(DateTime Value, bool AllDay, string ZoneId);

    internal static HealthCalendarImport Read(TextReader reader, TimeZoneInfo local)
    {
        var input = ReadComponents(reader);
        var changedSeries = input.Where(item => item.Field("RECURRENCE-ID") is not null)
            .Select(item => item.Uid).ToHashSet(StringComparer.Ordinal);
        var results = new List<CalendarImportEvent>();
        int skipped = 0;
        foreach (var item in input)
        {
            var mapped = changedSeries.Contains(item.Uid) ? null : ReadEvent(item, local);
            if (mapped is null) skipped++;
            else results.Add(mapped);
        }
        return new(results, skipped);
    }

    private static List<Component> ReadComponents(TextReader reader)
    {
        var components = new List<Component>();
        var stack = new Stack<string>();
        Component? current = null;
        List<Property>? alarm = null;
        bool calendar = false;
        foreach (string line in LogicalLines(reader))
        {
            string[] parts = PropertyParts(line);
            if (parts.Length < 2) continue;
            string name = parts[0].ToUpperInvariant();
            string value = parts[^1];
            if (name == "BEGIN")
            {
                string component = value.ToUpperInvariant();
                if (stack.Count == 0 && component == "VCALENDAR") calendar = true;
                if (stack.Count == 1 && stack.Peek() == "VCALENDAR" && component == "VEVENT")
                    current = new([], []);
                if (stack.Count == 2 && current is not null && component == "VALARM") alarm = [];
                stack.Push(component);
            }
            else if (name == "END")
            {
                if (stack.Count == 0 || !stack.Pop().Equals(value, StringComparison.OrdinalIgnoreCase))
                    throw new FormatException("The calendar has an incomplete component.");
                if (stack.Count == 2 && current is not null && alarm is not null && value.Equals("VALARM", StringComparison.OrdinalIgnoreCase))
                {
                    current.Alarms.Add(alarm);
                    alarm = null;
                }
                if (stack.Count == 1 && current is not null && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    components.Add(current);
                    current = null;
                }
            }
            else if (current is not null && stack.Count == 2) current.Fields.Add(new(name, parts[1..^1], value));
            else if (alarm is not null && stack.Count == 3) alarm.Add(new(name, parts[1..^1], value));
        }
        if (!calendar || stack.Count != 0) throw new FormatException("Choose a complete iCalendar (.ics) file.");
        return components;
    }

    private static IEnumerable<string> LogicalLines(TextReader reader)
    {
        var current = new StringBuilder();
        bool started = false;
        while (reader.ReadLine() is string line)
        {
            if (started && line.Length > 0 && line[0] is ' ' or '\t')
            {
                current.Append(line.AsSpan(1));
                continue;
            }
            if (started) yield return current.ToString();
            current.Clear().Append(line);
            started = true;
        }
        if (started) yield return current.ToString();
    }

    private static string[] PropertyParts(string line)
    {
        var fields = new List<string>();
        bool quoted = false;
        int start = 0;
        for (int pos = 0; pos < line.Length; pos++)
        {
            char character = line[pos];
            if (character == '"') quoted = !quoted;
            if (quoted || character is not (';' or ':')) continue;
            fields.Add(line[start..pos]);
            start = pos + 1;
            if (character != ':') continue;
            fields.Add(line[start..]);
            return fields.ToArray();
        }
        return [];
    }

    private static CalendarImportEvent? ReadEvent(Component item, TimeZoneInfo local)
    {
        if (item.Uid.Length == 0 || item.Value("STATUS")?.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true ||
            item.Fields.Any(field => field.Name is "EXDATE" or "EXRULE" or "RDATE" or "RECURRENCE-ID") ||
            ReadTime(item.Value("DTSTART"), item.Field("DTSTART")?.Parameter("TZID")) is not CalendarTime start ||
            HealthSchedule.Zone(start.ZoneId, local) is not TimeZoneInfo zone ||
            HealthSchedule.Moment(start.Value, zone) is not DateTimeOffset startAt) return null;

        DateTime end;
        if (item.Field("DTEND") is Property endField)
        {
            if (ReadTime(endField.Value, endField.Parameter("TZID")) is not CalendarTime endTime || start.AllDay != endTime.AllDay)
                return null;
            if (endTime.ZoneId == start.ZoneId) end = endTime.Value;
            else
            {
                if (HealthSchedule.Zone(endTime.ZoneId, local) is not TimeZoneInfo endZone ||
                    HealthSchedule.Moment(endTime.Value, endZone) is not DateTimeOffset endAt) return null;
                end = TimeZoneInfo.ConvertTime(endAt, zone).DateTime;
            }
        }
        else
        {
            var duration = item.Value("DURATION") is string specified ? ReadDuration(specified)
                : start.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
            if (duration is not TimeSpan span || span.Ticks < 0 || start.Value.Ticks > DateTime.MaxValue.Ticks - span.Ticks)
                return null;
            end = start.Value.Add(span);
        }
        if (end < start.Value || start.AllDay && (end.TimeOfDay != TimeSpan.Zero || end == start.Value) ||
            HealthSchedule.Moment(end, zone) is not DateTimeOffset endInstant || endInstant < startAt ||
            ReadRule(item.Value("RRULE"), start, zone) is not HealthRepeatRule repeat ||
            item.Fields.Count(field => field.Name == "RRULE") > 1) return null;

        string title = Unescape(item.Value("SUMMARY") ?? "").Trim();
        var kind = Enum.GetValues<HealthEventKind>().FirstOrDefault(candidate =>
            HealthSchedule.KindLabel(candidate).Equals(Unescape((item.Value("CATEGORIES") ?? "").Split(',')[0]), StringComparison.OrdinalIgnoreCase),
            HealthEventKind.Other);
        return new(new(0, 0, item.Uid, title.Length == 0 ? "Untitled event" : title, kind, start.Value, end, start.AllDay,
            start.ZoneId, Unescape(item.Value("LOCATION") ?? ""), Unescape(item.Value("DESCRIPTION") ?? ""), repeat,
            ReadReminder(item.Alarms), null), item.Value(SeriesUid) is string series ? Unescape(series) : null);
    }

    private static CalendarTime? ReadTime(string? text, string? zone)
    {
        if (text is null) return null;
        if (DateTime.TryParseExact(text, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return zone is null ? new(date, true, "") : null;
        bool utc = text.EndsWith('Z');
        if (utc && zone is not null) return null;
        if (utc) text = text[..^1];
        return DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? new(time, false, utc ? "UTC" : zone ?? "") : null;
    }

    private static HealthRepeatRule? ReadRule(string? rule, CalendarTime start, TimeZoneInfo zone)
    {
        if (rule is null) return HealthRepeatRule.Once;
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in rule.ToUpperInvariant().Split(';'))
        {
            string[] parts = pair.Split('=', 2);
            if (parts.Length != 2 || !fields.TryAdd(parts[0], parts[1])) return null;
        }
        if (!fields.Remove("FREQ", out var frequency) || !Enum.TryParse(frequency, ignoreCase: true, out HealthRepeat repeat) ||
            repeat is not (HealthRepeat.Daily or HealthRepeat.Weekly or HealthRepeat.Monthly)) return null;
        int interval = 1;
        if (fields.Remove("INTERVAL", out string? intervalValue) && (!Positive(intervalValue, out interval))) return null;
        int? count = null;
        if (fields.Remove("COUNT", out var countValue))
        {
            if (!Positive(countValue, out int occurrences)) return null;
            count = occurrences;
        }
        DateTime? until = null;
        if (fields.Remove("UNTIL", out var untilText))
        {
            if (count.HasValue || ReadTime(untilText, null) is not CalendarTime limit) return null;
            until = limit.AllDay ? limit.Value.Date.AddTicks(TimeSpan.TicksPerDay - 1)
                : limit.ZoneId == "UTC" ? TimeZoneInfo.ConvertTime(new DateTimeOffset(limit.Value, TimeSpan.Zero), zone).DateTime
                : limit.Value;
            if (until < start.Value) return null;
        }
        string weekday = start.Value.DayOfWeek.ToString()[..2].ToUpperInvariant();
        if (fields.Remove("BYDAY", out var byDay) && (repeat != HealthRepeat.Weekly || byDay != weekday)) return null;
        if (fields.Remove("BYMONTHDAY", out var monthDay) &&
            (repeat != HealthRepeat.Monthly || monthDay != start.Value.Day.ToString(CultureInfo.InvariantCulture))) return null;
        if (fields.Remove("WKST", out var weekStart) && weekStart is not ("MO" or "TU" or "WE" or "TH" or "FR" or "SA" or "SU"))
            return null;
        return fields.Count == 0 ? new(repeat, interval, count, until) : null;
    }

    private static bool Positive(string value, out int number) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;

    private static TimeSpan? ReadDuration(string text)
    {
        if (text.EndsWith('W'))
        {
            if ((text.StartsWith('P') || text.StartsWith("-P", StringComparison.Ordinal) || text.StartsWith("+P", StringComparison.Ordinal)) &&
                Positive(text[(text.IndexOf('P') + 1)..^1], out int weeks) && weeks <= TimeSpan.MaxValue.TotalDays / 7)
                return TimeSpan.FromDays(7d * weeks * (text.StartsWith('-') ? -1 : 1));
            return null;
        }
        string datePart = text.Split('T', 2)[0];
        if (datePart.Contains('Y') || datePart.Contains('M')) return null;
        try { return XmlConvert.ToTimeSpan(text.TrimStart('+')); }
        catch (Exception error) when (error is FormatException or OverflowException) { return null; }
    }

    private static int? ReadReminder(IEnumerable<List<Property>> alarms)
    {
        int? lead = null;
        foreach (var alarm in alarms)
        {
            if (!alarm.Any(property => property.Name == "ACTION" && property.Value.Equals("DISPLAY", StringComparison.OrdinalIgnoreCase))) continue;
            var trigger = alarm.FirstOrDefault(property => property.Name == "TRIGGER");
            if (trigger is null || trigger.Parameter("RELATED")?.Equals("END", StringComparison.OrdinalIgnoreCase) == true ||
                ReadDuration(trigger.Value) is not TimeSpan offset || offset > TimeSpan.Zero ||
                -offset.TotalMinutes > HealthSchedule.MaximumReminderMinutes || offset.Ticks % TimeSpan.TicksPerMinute != 0) continue;
            int minutes = (int)-offset.TotalMinutes;
            lead = lead.HasValue ? Math.Max(lead.Value, minutes) : minutes;
        }
        return lead;
    }

    internal static void Write(TextWriter writer, IEnumerable<HealthOccurrence> events, DateTimeOffset now)
    {
        var calendar = new CalendarWriter(writer);
        calendar.Begin();
        foreach (var row in events)
        {
            var item = row.Event;
            bool repeated = item.Repeat.Frequency != HealthRepeat.None;
            string uid = repeated
                ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Uid + "|" + row.Key))) + OccurrenceUidSuffix
                : item.Uid;
            calendar.BeginEvent(uid, now, repeated ? item.Uid : null);
            if (item.AllDay)
            {
                calendar.Line($"DTSTART;VALUE=DATE:{Day(row.LocalStart)}");
                calendar.Line($"DTEND;VALUE=DATE:{Day(row.LocalEnd)}");
            }
            else
            {
                calendar.Line($"DTSTART:{Utc(row.StartAt)}");
                if (row.EndAt > row.StartAt) calendar.Line($"DTEND:{Utc(row.EndAt)}");
            }
            calendar.EndEvent(item);
        }
        calendar.Line("END:VCALENDAR");
    }

    internal static void WriteSchedule(TextWriter writer, IEnumerable<HealthEvent> events, TimeZoneInfo local, DateTimeOffset now)
    {
        var schedule = events.Select(item =>
        {
            var zone = item.AllDay ? TimeZoneInfo.Utc : HealthSchedule.Zone(item.ZoneId, local)
                ?? throw new InvalidDataException("An event uses a time zone that is unavailable.");
            var id = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var ianaId) ? ianaId : zone.Id;
            return (Item: item, Zone: zone, Id: zone.Equals(TimeZoneInfo.Utc) ? "UTC" : id);
        }).ToArray();
        var calendar = new CalendarWriter(writer);
        calendar.Begin();
        foreach (var group in schedule.Where(row => row.Id != "UTC").GroupBy(row => row.Id, StringComparer.Ordinal))
            WriteTimeZone(calendar, group.Key, group.First().Zone, group.Select(row => row.Item).ToArray(), now);

        foreach (var (item, zone, id) in schedule)
        {
            calendar.BeginEvent(item.Uid, now);
            if (item.AllDay)
            {
                calendar.Line($"DTSTART;VALUE=DATE:{Day(item.Start)}");
                calendar.Line($"DTEND;VALUE=DATE:{Day(item.End)}");
            }
            else
            {
                calendar.Line(id == "UTC" ? $"DTSTART:{Clock(item.Start)}Z" : $"DTSTART;TZID=\"{id}\":{Clock(item.Start)}");
                if (item.End > item.Start)
                    calendar.Line(id == "UTC" ? $"DTEND:{Clock(item.End)}Z" : $"DTEND;TZID=\"{id}\":{Clock(item.End)}");
            }
            if (item.Repeat is { Frequency: not HealthRepeat.None } repeat)
            {
                string rule = $"FREQ={repeat.Frequency.ToString().ToUpperInvariant()}";
                if (repeat.Interval > 1) rule += $";INTERVAL={repeat.Interval.ToString(CultureInfo.InvariantCulture)}";
                if (repeat.Count is int count) rule += $";COUNT={count.ToString(CultureInfo.InvariantCulture)}";
                if (repeat.Until is DateTime until)
                    rule += $";UNTIL={(item.AllDay ? Day(until) : Utc(HealthSchedule.Moment(until, zone)
                        ?? throw new InvalidDataException("A repeat rule ends at an invalid local time.")))}";
                calendar.Line($"RRULE:{rule}");
            }
            calendar.EndEvent(item);
        }
        calendar.Line("END:VCALENDAR");
    }

    private static void WriteTimeZone(CalendarWriter calendar, string id, TimeZoneInfo zone,
        IReadOnlyList<HealthEvent> items, DateTimeOffset now)
    {
        if (id.Any(character => char.IsControl(character) || character == '"'))
            throw new InvalidDataException("An event uses an invalid time zone identifier.");
        calendar.Line("BEGIN:VTIMEZONE");
        calendar.Line($"TZID:{Escape(id)}");

        var rules = zone.GetAdjustmentRules();
        var firstYear = Math.Max(1, items.Min(item => item.Start.Year) - 1);
        int lastYear = items.Max(item => Math.Max(item.End.Year, item.Repeat.Until?.Year ?? item.End.Year));
        bool anyRepeats = items.Any(item => item.Repeat.Frequency != HealthRepeat.None);
        if (anyRepeats && rules.Length > 0)
        {
            var lastRule = rules[^1];
            int lastRuleYear = lastRule.DateEnd.Year == 9999 ? lastRule.DateStart.Year : lastRule.DateEnd.Year;
            lastYear = Math.Max(lastYear, Math.Max(now.Year, lastRuleYear) + 1);
        }

        var first = new DateTimeOffset(firstYear, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var through = lastYear >= 9999 ? DateTimeOffset.MaxValue
            : new DateTimeOffset(lastYear + 1, 1, 1, 0, 0, 0, TimeSpan.Zero);
        TimeSpan offset = zone.GetUtcOffset(first);
        WriteObservance(calendar, TimeZoneInfo.ConvertTime(first, zone).DateTime, offset, offset,
            zone.IsDaylightSavingTime(first));
        if (rules.Length > 0)
        {
            // Record offset changes from the system's time zone data, including historic base-offset changes.
            for (var day = first; day < through;)
            {
                var next = through - day > TimeSpan.FromDays(1) ? day.AddDays(1) : through;
                var nextOffset = zone.GetUtcOffset(next);
                if (offset != nextOffset)
                {
                    long before = day.ToUnixTimeSeconds(), after = next.ToUnixTimeSeconds();
                    while (after - before > 1)
                    {
                        long middle = before + (after - before) / 2;
                        if (zone.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(middle)) == offset) before = middle;
                        else after = middle;
                    }
                    var change = DateTimeOffset.FromUnixTimeSeconds(after);
                    WriteObservance(calendar, TimeZoneInfo.ConvertTime(change.AddSeconds(-1), zone).DateTime.AddSeconds(1),
                        offset, nextOffset, zone.IsDaylightSavingTime(change));
                    offset = nextOffset;
                }
                day = next;
            }
            if (anyRepeats && lastYear < 9999 && rules[^1] is { DaylightDelta: var delta } rule &&
                delta != TimeSpan.Zero && rule.DateEnd.Year == 9999)
            {
                var standard = zone.BaseUtcOffset + rule.BaseUtcOffsetDelta;
                WriteAnnualChange(rule.DaylightTransitionStart, standard, standard + delta, true);
                WriteAnnualChange(rule.DaylightTransitionEnd, standard + delta, standard, false);
            }
        }
        calendar.Line("END:VTIMEZONE");

        void WriteAnnualChange(TimeZoneInfo.TransitionTime transition, TimeSpan from, TimeSpan to, bool daylight)
        {
            int year = lastYear + 1;
            var monthStart = new DateTime(year, transition.Month, 1);
            int daysInMonth = DateTime.DaysInMonth(year, transition.Month);
            int day = transition.Day;
            string pattern = $"BYMONTHDAY={day.ToString(CultureInfo.InvariantCulture)}";
            if (!transition.IsFixedDateRule)
            {
                day = 1 + ((int)transition.DayOfWeek - (int)monthStart.DayOfWeek + 7) % 7 + 7 * (transition.Week - 1);
                if (day > daysInMonth) day -= 7;
                int week = transition.Week == 5 ? -1 : transition.Week;
                pattern = $"BYDAY={week.ToString(CultureInfo.InvariantCulture)}{transition.DayOfWeek.ToString()[..2].ToUpperInvariant()}";
            }
            var start = monthStart.AddDays(Math.Min(day, daysInMonth) - 1).Add(transition.TimeOfDay.TimeOfDay);
            if (start.Year < 2 || start.Year >= 9999) return;
            var moment = new DateTimeOffset(start, from);
            if (moment <= through || zone.GetUtcOffset(moment.AddSeconds(-1)) != from ||
                zone.GetUtcOffset(moment.AddSeconds(1)) != to) return;
            WriteObservance(calendar, start, from, to, daylight,
                $"FREQ=YEARLY;BYMONTH={transition.Month.ToString(CultureInfo.InvariantCulture)};{pattern}");
        }
    }

    private static void WriteObservance(CalendarWriter calendar, DateTime start, TimeSpan from, TimeSpan to, bool daylight,
        string? rule = null)
    {
        string name = daylight ? "DAYLIGHT" : "STANDARD";
        calendar.Line($"BEGIN:{name}");
        calendar.Line($"DTSTART:{Clock(start)}");
        calendar.Line($"TZOFFSETFROM:{Offset(from)}");
        calendar.Line($"TZOFFSETTO:{Offset(to)}");
        if (rule is not null) calendar.Line($"RRULE:{rule}");
        calendar.Line($"END:{name}");
    }

    private sealed class CalendarWriter(TextWriter writer)
    {
        internal void Begin()
        {
            Line("BEGIN:VCALENDAR");
            Line("VERSION:2.0");
            Line("PRODID:-//CalorieContext//Health Schedule//EN");
        }

        internal void BeginEvent(string uid, DateTimeOffset now, string? seriesUid = null)
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{Escape(uid)}");
            if (seriesUid is not null) Line($"{SeriesUid}:{Escape(seriesUid)}");
            Line($"DTSTAMP:{Utc(now)}");
        }

        internal void EndEvent(HealthEvent item)
        {
            Line("CLASS:PRIVATE");
            Line($"SUMMARY:{Escape(item.Title)}");
            Line($"CATEGORIES:{Escape(HealthSchedule.KindLabel(item.Kind))}");
            if (item.Location.Length > 0) Line($"LOCATION:{Escape(item.Location)}");
            if (item.ReminderMinutes is int lead)
            {
                Line("BEGIN:VALARM");
                Line("ACTION:DISPLAY");
                Line($"TRIGGER:{(lead == 0 ? "PT0M" : $"-PT{lead.ToString(CultureInfo.InvariantCulture)}M")}");
                Line($"DESCRIPTION:{Escape(item.Title)}");
                Line("END:VALARM");
            }
            Line("END:VEVENT");
        }

        internal void Line(string value)
        {
            int length = 0;
            foreach (var rune in value.EnumerateRunes())
            {
                if (length + rune.Utf8SequenceLength > 75)
                {
                    writer.Write("\r\n ");
                    length = 1;
                }
                writer.Write(rune.ToString());
                length += rune.Utf8SequenceLength;
            }
            writer.Write("\r\n");
        }
    }

    private static string Offset(TimeSpan value) => (value < TimeSpan.Zero ? "-" : "+") + value.Duration().ToString(@"hh\mm", CultureInfo.InvariantCulture);
    private static string Day(DateTime value) => value.ToString(DayFormat, CultureInfo.InvariantCulture);
    private static string Clock(DateTime value) => value.ToString(TimeFormat, CultureInfo.InvariantCulture);
    private static string Utc(DateTimeOffset value) => Clock(value.UtcDateTime) + "Z";
    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\r\n", "\\n").Replace("\r", "\\n")
        .Replace("\n", "\\n").Replace(",", "\\,").Replace(";", "\\;");

    private static string Unescape(string value)
    {
        var text = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            if (character == '\\' && i + 1 < value.Length)
            {
                char escaped = value[i + 1];
                if (escaped is 'n' or 'N' or '\\' or ';' or ',')
                {
                    character = escaped is 'n' or 'N' ? '\n' : escaped;
                    i++;
                }
            }
            text.Append(character);
        }
        return text.ToString();
    }
}
