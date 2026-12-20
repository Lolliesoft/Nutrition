using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public enum DiaryTargetKind { Calories, Protein, Carbs, Fat }

public sealed record DiaryTransferTargets(
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] double? Calories,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] double? Protein,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] double? Carbs,
    [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] double? Fat)
{
    public double? Amount(DiaryTargetKind kind) => kind switch
    {
        DiaryTargetKind.Calories => Calories,
        DiaryTargetKind.Protein => Protein,
        DiaryTargetKind.Carbs => Carbs,
        DiaryTargetKind.Fat => Fat,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public readonly record struct TargetDiaryChange(DiaryTargetKind Kind, double? Local, double? Incoming);
public readonly record struct TargetDiaryChoice(TargetDiaryChange Change, bool UseIncoming);

public static class DiaryTargetTransfer
{
    public const string CaloriesKey = "calorie_target";
    public const string ProteinKey = "protein_target";
    public const string CarbsKey = "carb_target";
    public const string FatKey = "fat_target";

    public static IReadOnlyList<DiaryTargetKind> Kinds { get; } = Array.AsReadOnly(Enum.GetValues<DiaryTargetKind>());

    public static string Key(DiaryTargetKind kind) => kind switch
    {
        DiaryTargetKind.Calories => CaloriesKey,
        DiaryTargetKind.Protein => ProteinKey,
        DiaryTargetKind.Carbs => CarbsKey,
        DiaryTargetKind.Fat => FatKey,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static bool IsValidAmount(double? amount) => amount is null || double.IsFinite(amount.Value) && amount.Value > 0;

    public static string Display(DiaryTargetKind kind, double? amount) => amount is double value
        ? $"{value:G} {(kind == DiaryTargetKind.Calories ? "kcal" : "g")}" : "Not set";

    public static TargetDiaryChange[] Compare(DiaryTransferTargets local, DiaryTransferTargets? incoming) => incoming is null ? [] :
        Kinds.Select(kind => new TargetDiaryChange(kind, local.Amount(kind), incoming.Amount(kind)))
            .Where(change => change.Local != change.Incoming).ToArray();

    public static bool ChoicesMatch(IReadOnlyList<TargetDiaryChange> changes,
        IReadOnlyDictionary<DiaryTargetKind, TargetDiaryChoice>? choices) =>
        changes.Count == (choices?.Count ?? 0) && (choices is null || changes.All(change =>
            choices.TryGetValue(change.Kind, out var choice) && choice.Change == change));
}

public sealed record DiaryExportContent(string Label, bool IncludeDiary, bool IncludeTargets, bool IncludeCustomFoods = false,
    bool IncludeSavedMeals = false, bool IncludeMealDrafts = false,
    bool IncludeCalendar = false, bool IncludeTemplates = false)
{
    public bool HasDateRange => IncludeDiary || IncludeMealDrafts || IncludeCalendar;

    public static IReadOnlyList<DiaryExportContent> Options { get; } = Array.AsReadOnly<DiaryExportContent>(
    [
        new("Diary only", true, false),
        new("Diary and daily targets", true, true),
        new("Daily targets only", false, true),
        new("Custom foods only", false, false, IncludeCustomFoods: true),
        new("Saved meals only", false, false, IncludeSavedMeals: true),
        new("Meal Planner drafts only", false, false, IncludeMealDrafts: true),
        new("Target schedule", false, false, IncludeCalendar: true),
        new("Target templates", false, false, IncludeTemplates: true),
        new("Target schedule and templates", false, false, IncludeCalendar: true, IncludeTemplates: true)
    ]);

    public override string ToString() => Label;
}
