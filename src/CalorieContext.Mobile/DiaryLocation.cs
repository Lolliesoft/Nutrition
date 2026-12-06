using System.Globalization;

namespace CalorieContext.Mobile;

internal enum DailyTab { Diary, Food, Health, Trends }

internal readonly record struct DiaryLocation(DailyTab Tab, DateOnly? SelectedDay)
{
    private const string DateFormat = "yyyy-MM-dd";

    internal DateOnly Day(DateOnly today) => SelectedDay ?? today;

    internal string? SavedDay => SelectedDay?.ToString(DateFormat, CultureInfo.InvariantCulture);

    internal DiaryLocation SelectDay(DateOnly day, DateOnly today) =>
        this with { SelectedDay = day == today ? null : day };

    internal static DiaryLocation Restore(string? tab, string? date) => new(
        Enum.TryParse<DailyTab>(tab, out var parsed) && Enum.GetName(parsed) == tab ? parsed : DailyTab.Diary,
        DateOnly.TryParseExact(date, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null);
}
