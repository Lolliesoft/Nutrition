namespace CalorieContext.Core;

// The first bit always means the selected date, independent of the system's first weekday.
public static class TargetRecurrence
{
    public const int MaxWeeks = 12;

    public static int Preset(DateOnly start, bool weekend)
    {
        int mask = 0;
        for (int i = 0; i < 7 && start.DayNumber + i <= DateOnly.MaxValue.DayNumber; i++)
            if ((start.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) == weekend)
                mask |= 1 << i;
        return mask;
    }

    public static DateOnly[] Dates(DateOnly start, int weeks, int mask, bool wholeWeeks)
    {
        if (weeks is < 1 or > MaxWeeks || mask is < 1 or > 127 || wholeWeeks && mask != 1)
            throw new ArgumentException("Choose 1 to 12 weeks and at least one weekday.");
        var result = new List<DateOnly>();
        for (int i = 0; i < 7 * weeks; i++)
        {
            if ((mask & (1 << (i % 7))) == 0) continue;
            if (start.DayNumber + i + (wholeWeeks ? 6 : 0) > DateOnly.MaxValue.DayNumber)
                throw new ArgumentException("Choose a shorter range or an earlier date.");
            result.Add(start.AddDays(i));
        }
        return result.ToArray();
    }
}
