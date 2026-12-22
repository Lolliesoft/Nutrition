using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal enum WeightUnit { Kilograms, Pounds }

internal sealed record WeightCheckIn(DateOnly Day, double Amount, WeightUnit Unit)
{
    internal double AmountIn(WeightUnit unit) => WeightDiaryTransfer.AmountIn(Amount, Symbol(Unit), Symbol(unit));

    internal string Format(WeightUnit unit) => DiaryTargets.Format(AmountIn(unit), Symbol(unit));

    internal static bool IsValidAmount(double amount, WeightUnit unit) =>
        (unit is WeightUnit.Kilograms or WeightUnit.Pounds) && WeightDiaryTransfer.IsValidAmount(amount, Symbol(unit));

    internal static string Symbol(WeightUnit unit) => unit == WeightUnit.Kilograms ? WeightDiaryTransfer.Kilograms : WeightDiaryTransfer.Pounds;
}

internal sealed record ActivityCheckIn(long Id, DateOnly Day, string Name, double Minutes)
{
    internal const int MaxNameLength = 80;
    internal const int MaxMinutes = 24 * 60;

    internal DiaryActivityEnergy? Energy { get; init; }
    public string Details => $"{FormatMinutes(Minutes)} · {EnergyLabel}";
    internal string EnergyLabel => ActivityCalories.EnergyLabel(Energy);
    internal static string FormatMinutes(double minutes) => $"{minutes:#,##0.##} min";
    internal static bool IsValidDuration(double minutes) => minutes is > 0 and <= MaxMinutes;
}

internal sealed record CheckInDay(WeightCheckIn? Weight, IReadOnlyList<ActivityCheckIn> Activities, WeightUnit PreferredUnit)
{
    internal WeightCheckIn? EstimateWeight { get; init; }
    internal WorkoutEntry[] Workouts { get; init; } = [];
    internal double ActivityMinutes => Activities.Sum(static activity => activity.Minutes);
}

internal readonly record struct ActivityDayTotal(DateOnly Day, double Minutes, int Sessions = 1);

internal sealed record DatedSummaryRow(DateOnly Day, string Value)
{
    public string Date => Day.ToString("ddd, MMM d");
}

internal sealed record WeekCheckIns(IReadOnlyList<WeightCheckIn> Weights, IReadOnlyList<ActivityDayTotal> ActivityDays)
{
    internal static readonly WeekCheckIns Empty = new([], []);
    internal double ActivityMinutes => ActivityDays.Sum(static day => day.Minutes);
}
