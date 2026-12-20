using System.Security.Cryptography;
using System.Text.Json;

namespace CalorieContext.Core;

public sealed record CustomFoodSnapshot(string Name, string Serving, DiaryTransferNutrition Nutrition)
{
    internal bool IsValid => ValidText(Name) && ValidText(Serving) && Nutrition is { IsFinite: true } &&
        DiaryTransferNutrition.Fields.All(nutrient => nutrient.Read(Nutrition) is not double amount || double.IsFinite(amount) && amount >= 0);

    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this, AndroidDiaryJsonContext.Default.CustomFoodSnapshot)));

    private static bool ValidText(string? text) => text is { Length: <= 8192 } && !string.IsNullOrWhiteSpace(text);

    public static CustomFoodComparisonRow[] Compare(CustomFoodSnapshot? local, CustomFoodSnapshot incoming)
    {
        var rows = new List<CustomFoodComparisonRow>
        {
            new("Food name", local?.Name ?? "—", incoming.Name),
            new("Serving", local?.Serving ?? "—", incoming.Serving)
        };
        foreach (var (label, unit, read) in DiaryTransferNutrition.Fields)
        {
            double? before = local is null ? null : read(local.Nutrition);
            double? after = read(incoming.Nutrition);
            if (before.HasValue || after.HasValue || label == "Calories")
                rows.Add(new(label, DiaryTransferNutrition.DisplayAmount(before, unit), DiaryTransferNutrition.DisplayAmount(after, unit)));
        }
        return rows.ToArray();
    }
}

public sealed record CustomFoodTransfer(Guid Id, Guid Revision, CustomFoodSnapshot Food)
{
    internal bool IsValid => Id != Guid.Empty && Revision != Guid.Empty && Food?.IsValid == true;
}

public enum CustomFoodChangeKind { Add, Update, Link }

public sealed record CustomFoodChange(CustomFoodTransfer Incoming, CustomFoodChangeKind Kind,
    CustomFoodSnapshot? Local = null, string? LocalKey = null);

public sealed record CustomFoodChoice(CustomFoodChange Change, bool UseIncoming);

public sealed record CustomFoodComparisonRow(string Label, string Local, string Incoming);

public sealed class CustomFoodReviewItem(CustomFoodChange change, string local, string incoming, bool useIncoming)
{
    public CustomFoodChange Change { get; } = change;
    public string Name => Change.Incoming.Food.Name;
    public string[] Options { get; } = change.Kind switch
    {
        CustomFoodChangeKind.Add => ["Skip this food", $"Add to {local}"],
        CustomFoodChangeKind.Link => ["Skip this food", "Link existing food"],
        _ => [$"Keep {local}", $"Use {incoming}"]
    };
    public int SelectedIndex { get; set; } = useIncoming ? 1 : 0;
    public CustomFoodComparisonRow[] Comparison => CustomFoodSnapshot.Compare(Change.Local, Change.Incoming.Food);
}
