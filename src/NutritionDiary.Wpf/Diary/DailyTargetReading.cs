using System.Globalization;
using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal readonly record struct DailyTargetDefinition(string Key, string Label, string Unit, bool Minimum)
{
    public static IReadOnlyList<DailyTargetDefinition> Food { get; } =
    [
        new(DiaryTargetTransfer.CaloriesKey, "Calories", "Calories", false),
        new(DiaryTargetTransfer.CarbsKey, "Carbs", "g", false),
        new(DiaryTargetTransfer.FatKey, "Fat", "g", false),
        new(DiaryTargetTransfer.ProteinKey, "Protein", "g", false),
        new("fiber_target", "Fibre", "g", true)
    ];

    public static IReadOnlyList<DailyTargetDefinition> All { get; } =
    [.. Food, new("exercise_target", "Exercise", "min", true), new("water_target", "Fluid", "cups", true)];
}

internal enum DailyTargetStatus { Progress, AtLimit, Over, Met, Partial, Unknown, Unset }

internal readonly record struct DailyTargetReading(double? Amount, double? Goal, bool Minimum, string? Coverage,
    DailyTargetStatus Status, double? Percent, double Difference)
{
    public static DailyTargetReading Create(double? amount, double? goal, bool minimum, string? coverage = null)
    {
        amount = EnergyBalance.Known(amount);
        goal = EnergyBalance.Known(goal) is double valid && valid > 0 ? valid : null;
        double? percent = amount / goal * 100;
        double difference = Math.Abs((amount - goal) ?? 0);
        var status = (amount, goal, coverage) switch
        {
            (null, _, _) => DailyTargetStatus.Unknown,
            (_, _, not null) => DailyTargetStatus.Partial,
            (_, null, _) => DailyTargetStatus.Unset,
            (double recorded, double target, _) when minimum && recorded >= target => DailyTargetStatus.Met,
            (double recorded, double target, _) when recorded > target => DailyTargetStatus.Over,
            (double recorded, double target, _) when recorded == target => DailyTargetStatus.AtLimit,
            _ => DailyTargetStatus.Progress
        };
        return new(amount, goal, minimum, coverage, status, percent, difference);
    }

    public double Fraction => Math.Clamp(Percent.GetValueOrDefault() / 100, 0, 1);

    public string PercentLabel => Percent switch
    {
        null => "—",
        >= 10000 => "9999%+",
        double percent => (Coverage is null ? "" : "≥") + FormatPercent(percent) + "%"
    };

    public string AmountLabel(string unit) => Goal is double target
        ? $"{Number(Amount)} / {Quantity(target, unit, spoken: false)}"
        : Amount is double amount ? Quantity(amount, unit, spoken: false) : "—";

    public string StatusLabel(string unit) => Status switch
    {
        DailyTargetStatus.Over => $"{DifferenceLabel(unit, spoken: false)} over",
        DailyTargetStatus.AtLimit => "At limit",
        DailyTargetStatus.Met => Difference == 0 ? "Goal met" : $"{DifferenceLabel(unit, spoken: false)} above",
        DailyTargetStatus.Partial => "Partial total",
        DailyTargetStatus.Unknown => "Unknown",
        DailyTargetStatus.Unset => "No target",
        _ => $"{DifferenceLabel(unit, spoken: false)} left"
    };

    public string AccessibleText(string label, string unit)
    {
        string amount = Amount is double actual ? $"{Quantity(actual, unit, spoken: true)} recorded." : "Amount unknown.";
        string target = Goal is double goal
            ? $"{(Minimum ? "Minimum" : "Budget")} of {Quantity(goal, unit, spoken: true)}."
            : "No target set.";
        string progress = Percent switch
        {
            null => "",
            >= 10000 => " More than 9,999 percent.",
            double percent => $" {(Coverage is null ? "" : "At least ")}{FormatPercent(percent)} percent."
        };
        string status = Status switch
        {
            DailyTargetStatus.Partial => $" {Coverage}",
            DailyTargetStatus.Over => $" {DifferenceLabel(unit, spoken: true)} over budget.",
            DailyTargetStatus.AtLimit => " At the limit.",
            DailyTargetStatus.Met => Difference == 0 ? " Minimum met." : $" {DifferenceLabel(unit, spoken: true)} above the minimum.",
            DailyTargetStatus.Progress => $" {DifferenceLabel(unit, spoken: true)} left.",
            _ => ""
        };
        return $"{label}. {amount} {target}{progress}{status}";
    }

    private string FormatPercent(double percent) =>
        (Coverage is null ? percent : Math.Floor(percent * 10) / 10).ToString("0.#", CultureInfo.CurrentCulture);

    private string DifferenceLabel(string unit, bool spoken) =>
        Difference is > 0 and < 0.01
            ? (spoken ? "less than " : "<") + Quantity(0.01, unit, spoken)
            : Quantity(Difference, unit, spoken);

    private static string Number(double? value) => value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";

    private static string Quantity(double value, string unit, bool spoken)
    {
        string word = (unit, spoken, value == 1) switch
        {
            ("g", true, true) => "gram",
            ("g", true, false) => "grams",
            ("min", true, true) => "minute",
            ("min", true, false) => "minutes",
            ("cups", _, true) => "cup",
            _ => unit
        };
        return $"{Number(value)} {word}";
    }
}
