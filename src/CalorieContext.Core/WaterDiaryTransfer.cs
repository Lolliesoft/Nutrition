using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public readonly record struct DiaryTransferWater([property: JsonRequired] DateOnly Day, [property: JsonRequired] long Millilitres);

public readonly record struct WaterDiaryChange(DateOnly Day, long? LocalMillilitres, long IncomingMillilitres);

public readonly record struct WaterDiaryChoice(WaterDiaryChange Change, bool UseIncoming);

public static class WaterDiaryTransfer
{
    public const int MillilitresPerCup = 250;
    public const long MaxMillilitres = (long)int.MaxValue * MillilitresPerCup;

    public static bool IsValidTotal(long amount) => amount is >= 0 and <= MaxMillilitres;

    public static double Cups(long amount) => (double)amount / MillilitresPerCup;

    public static WaterDiaryChange[] Compare(IEnumerable<DiaryTransferWater> incoming,
        IReadOnlyDictionary<DateOnly, long> local)
    {
        var changes = new List<WaterDiaryChange>();
        foreach (var water in incoming.OrderBy(item => item.Day))
        {
            long? existing = local.TryGetValue(water.Day, out long amount) ? amount : null;
            if (existing != water.Millilitres)
                changes.Add(new(water.Day, existing, water.Millilitres));
        }
        return changes.ToArray();
    }

    public static bool ChoicesMatch(IReadOnlyList<WaterDiaryChange> changes, IReadOnlyDictionary<DateOnly, WaterDiaryChoice>? choices)
    {
        if (changes.Count != (choices?.Count ?? 0))
            return false;
        return choices is null || changes.All(change => choices.TryGetValue(change.Day, out var choice) && choice.Change == change);
    }
}
