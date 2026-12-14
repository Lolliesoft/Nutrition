using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record DiaryActivityEnergy([property: JsonRequired] double Calories,
    [property: JsonRequired] string Method, double? Weight = null, double? Rate = null, double? Met = null);

public sealed record DiaryActivity([property: JsonRequired] string Name, [property: JsonRequired] double Minutes,
    DiaryActivityEnergy? Energy = null);

public sealed record DiaryTransferActivity([property: JsonRequired] Guid Id, [property: JsonRequired] DateOnly Day,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] DiaryActivity? Value);

public sealed record ActivityDiaryChange(DiaryTransferActivity? Local, DiaryTransferActivity Incoming)
{
    public DateOnly Day => Incoming.Day;
}

public sealed record ActivityDiaryChoice(ActivityDiaryChange Change, bool UseIncoming);

public static class ActivityDiaryTransfer
{
    public const int MaxNameLength = 8192;
    public const string UnavailableEnergy = "unavailable";

    public static bool IsValidMinutes(double minutes) => double.IsFinite(minutes) && minutes > 0;

    public static bool IsValid(DiaryActivity activity) =>
        activity.Name is { Length: <= MaxNameLength } && !string.IsNullOrWhiteSpace(activity.Name) &&
        IsValidMinutes(activity.Minutes) && (activity.Energy is not { } energy ||
            energy.Method is { Length: <= 128 } && !string.IsNullOrWhiteSpace(energy.Method) &&
            energy.Method != UnavailableEnergy && double.IsFinite(energy.Calories) && energy.Calories >= 0 &&
            IsNonnegative(energy.Weight) && IsNonnegative(energy.Rate) && IsNonnegative(energy.Met));

    private static bool IsNonnegative(double? amount) => amount is null || double.IsFinite(amount.Value) && amount >= 0;

    public static string EnergySource(string method) => method switch
    {
        "met" => "MET estimate",
        "custom-active" => "Custom estimate",
        "device-active" => "Device active",
        "manual-active" => "Manual active",
        UnavailableEnergy => "Calories unavailable",
        _ => "Total / unknown"
    };

    public static string Display(DiaryTransferActivity? activity, DateOnly reviewDay)
    {
        if (activity is null)
            return "No activity recorded";
        string date = activity.Day == reviewDay ? "" : $"{activity.Day:d}\n";
        if (activity.Value is not { } entry)
            return date + "Activity removed";
        string energy = entry.Energy is { } amounts
            ? $"{amounts.Calories:G} kcal · {EnergySource(amounts.Method)}" : "Calories unavailable";
        return $"{date}{entry.Name}\n{entry.Minutes:G} min · {energy}";
    }

    public static ActivityDiaryChange[] Compare(IEnumerable<DiaryTransferActivity> incoming,
        IReadOnlyDictionary<Guid, DiaryTransferActivity> local) => incoming
        .OrderBy(item => item.Day).ThenBy(item => item.Value?.Name ?? local.GetValueOrDefault(item.Id)?.Value?.Name)
        .ThenBy(item => item.Id)
        .Select(item => new ActivityDiaryChange(local.GetValueOrDefault(item.Id), item))
        .Where(change => change.Local != change.Incoming).ToArray();

    public static bool ChoicesMatch(IReadOnlyList<ActivityDiaryChange> changes,
        IReadOnlyDictionary<Guid, ActivityDiaryChoice>? choices) =>
        changes.Count == (choices?.Count ?? 0) && (choices is null || changes.All(change =>
            choices.TryGetValue(change.Incoming.Id, out var choice) && choice.Change == change));
}
