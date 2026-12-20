using System.Globalization;

namespace NutritionDiary.Wpf;

internal readonly record struct ReportRange(DateOnly Start, DateOnly End)
{
    public int Days => End.DayNumber - Start.DayNumber + 1;
    public DateOnly DateAt(int offset) => Start.AddDays(offset);
    public bool Contains(DateOnly day) => day >= Start && day <= End;
    public string Label => Start == End ? End.ToString("d") : $"{Start:d} – {End:d}";

    public static ReportRange EndingOn(DateOnly end, int days) =>
        new(DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - days + 1)), end);

    public static ReportRange StartingOn(DateOnly start, int days) =>
        new(start, start.AddDays(Math.Min(days - 1, DateOnly.MaxValue.DayNumber - start.DayNumber)));

    public static ReportRange EndingOnMonths(DateOnly end, int months)
    {
        int monthsSinceJanuary1 = (end.Year - 1) * 12 + end.Month - 1;
        var start = monthsSinceJanuary1 < months ? DateOnly.MinValue : end.AddMonths(-months).AddDays(1);
        return new(start, end);
    }

    public ReportRange? Previous() => Start.DayNumber < Days ? null : new(Start.AddDays(-Days), Start.AddDays(-1));
    public static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
