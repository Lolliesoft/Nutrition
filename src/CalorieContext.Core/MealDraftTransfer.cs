using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record MealDraftFood([property: JsonRequired] string Meal, [property: JsonRequired] SavedMealTransferFood Food)
{
    internal bool IsValid => SavedMealSnapshot.ValidText(Meal) && Food is { IsValid: true };
    public string Display => $"{Meal}\n{Food.Display}";
}

public sealed record MealDraftSnapshot([property: JsonRequired] DateOnly Day, [property: JsonRequired] MealDraftFood[] Foods)
{
    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this, AndroidDiaryJsonContext.Default.MealDraftSnapshot)));
}

public sealed record MealDraftTransfer([property: JsonRequired] Guid Revision, [property: JsonRequired] MealDraftSnapshot Draft);

public sealed record MealDraftChange(MealDraftTransfer Incoming, MealDraftSnapshot Local, bool HasLocalVersion)
{
    public DateOnly Day => Incoming.Draft.Day;
    public bool CanAdd => Local.Foods.Length == 0 && !HasLocalVersion;
}

public sealed record MealDraftChoice(MealDraftChange Change, bool UseIncoming);

public sealed class MealDraftReviewItem(MealDraftChange change, string local, string incoming, bool useIncoming)
{
    public MealDraftChange Change { get; } = change;
    public string DateLabel => Change.Day.ToString("ddd, MMM d, yyyy");
    public string[] Options { get; } =
    [
        $"Keep {local}",
        change.Incoming.Draft.Foods.Length == 0 ? $"Clear draft in {local}" : change.CanAdd ? $"Add to {local}" : $"Use {incoming}"
    ];
    public int SelectedIndex { get; set; } = useIncoming ? 1 : 0;

    public SavedMealComparisonRow[] Comparison
    {
        get
        {
            var before = Change.Local.Foods;
            var after = Change.Incoming.Draft.Foods;
            var rows = new List<SavedMealComparisonRow> { new("Draft", DraftSize(before.Length), DraftSize(after.Length)) };
            for (int index = 0; index < Math.Max(before.Length, after.Length); index++)
            {
                var previous = before.ElementAtOrDefault(index);
                var next = after.ElementAtOrDefault(index);
                rows.Add(new($"Food {index + 1}", previous?.Display ?? "—", next?.Display ?? "—"));
                SavedMealComparisonRow.AddNutrientChanges(rows, previous?.Food, next?.Food);
            }
            return rows.ToArray();
        }
    }

    private static string DraftSize(int count) => count == 0 ? "No planned foods" : $"{count:N0} planned {(count == 1 ? "food" : "foods")}";
}
