using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public readonly record struct DiaryWeight([property: JsonRequired] double Amount, [property: JsonRequired] string Unit);

public readonly record struct DiaryTransferWeight(
    [property: JsonRequired] DateOnly Day,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] DiaryWeight? Value);

public readonly record struct WeightDiaryChange(DiaryTransferWeight? Local, DiaryTransferWeight Incoming)
{
    public DateOnly Day => Incoming.Day;
}

public readonly record struct WeightDiaryChoice(WeightDiaryChange Change, bool UseIncoming);

public static class WeightDiaryTransfer
{
    public const string Kilograms = "kg";
    public const string Pounds = "lb";
    private const double KilogramsPerPound = 0.45359237;

    public static double AmountIn(double amount, string fromUnit, string toUnit) =>
        fromUnit == toUnit ? amount : toUnit == Kilograms ? amount * KilogramsPerPound : amount / KilogramsPerPound;

    public static bool IsValidAmount(double amount, string? unit) => double.IsFinite(amount) && amount > 0 &&
        (unit switch
        {
            Kilograms => double.IsFinite(AmountIn(amount, Kilograms, Pounds)),
            Pounds => AmountIn(amount, Pounds, Kilograms) > 0,
            _ => false
        });

    public static string Display(DiaryTransferWeight? weight) => weight switch
    {
        { Value: DiaryWeight value } => $"{value.Amount:G} {value.Unit}",
        null => "No weigh-in",
        _ => "Weight cleared"
    };

    public static WeightDiaryChange[] Compare(IEnumerable<DiaryTransferWeight> incoming,
        IReadOnlyDictionary<DateOnly, DiaryTransferWeight> local)
    {
        var changes = new List<WeightDiaryChange>();
        foreach (var weight in incoming.OrderBy(item => item.Day))
        {
            DiaryTransferWeight? existing = local.TryGetValue(weight.Day, out var recorded) ? recorded : null;
            if (existing != weight)
                changes.Add(new(existing, weight));
        }
        return changes.ToArray();
    }

    public static bool ChoicesMatch(IReadOnlyList<WeightDiaryChange> changes,
        IReadOnlyDictionary<DateOnly, WeightDiaryChoice>? choices)
    {
        if (changes.Count != (choices?.Count ?? 0))
            return false;
        return choices is null || changes.All(change => choices.TryGetValue(change.Day, out var choice) && choice.Change == change);
    }
}
