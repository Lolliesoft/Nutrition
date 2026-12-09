namespace CalorieContext.Mobile;

internal enum WeightUnit { Kilograms, Pounds }

internal sealed record WeightCheckIn(DateOnly Day, double Amount, WeightUnit Unit)
{
    private const double KilogramsPerPound = 0.45359237;

    internal double AmountIn(WeightUnit unit) => unit == Unit ? Amount
        : unit == WeightUnit.Kilograms ? Amount * KilogramsPerPound : Amount / KilogramsPerPound;

    internal string Format(WeightUnit unit) => DiaryTargets.Format(AmountIn(unit), Symbol(unit));

    internal static bool IsValidAmount(double amount, WeightUnit unit) =>
        double.IsFinite(amount) && amount > 0 &&
        (unit switch
        {
            WeightUnit.Kilograms => double.IsFinite(amount / KilogramsPerPound),
            WeightUnit.Pounds => amount * KilogramsPerPound > 0,
            _ => false
        });

    internal static string Symbol(WeightUnit unit) => unit == WeightUnit.Kilograms ? "kg" : "lb";
}

internal sealed record ActivityCheckIn(long Id, DateOnly Day, string Name, int Minutes)
{
    internal const int MaxNameLength = 80;
    internal const int MaxMinutes = 24 * 60;

    public string Duration => FormatMinutes(Minutes);
    internal static string FormatMinutes(long minutes) => $"{minutes:N0} min";
    internal static bool IsValidDuration(int minutes) => minutes is > 0 and <= MaxMinutes;
}

internal sealed record CheckInDay(WeightCheckIn? Weight, IReadOnlyList<ActivityCheckIn> Activities, WeightUnit PreferredUnit)
{
    internal long ActivityMinutes => Activities.Sum(static activity => (long)activity.Minutes);
}

internal readonly record struct ActivityDayTotal(DateOnly Day, long Minutes);

internal sealed record DatedSummaryRow(DateOnly Day, string Value)
{
    public string Date => Day.ToString("ddd, MMM d");
}

internal sealed record WeekCheckIns(IReadOnlyList<WeightCheckIn> Weights, IReadOnlyList<ActivityDayTotal> ActivityDays)
{
    internal static readonly WeekCheckIns Empty = new([], []);
    internal long ActivityMinutes => ActivityDays.Sum(static day => day.Minutes);
}
