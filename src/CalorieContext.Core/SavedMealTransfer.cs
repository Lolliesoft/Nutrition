using System.Security.Cryptography;
using System.Text.Json;

namespace CalorieContext.Core;

public sealed record SavedMealTransferFood(string Name, string? Serving, double? Quantity,
    DiaryTransferNutrition Nutrition, double? Oxalate = null)
{
    public const string UnspecifiedPortion = "Logged portion";

    internal bool IsValid => SavedMealSnapshot.ValidText(Name) &&
        (Serving is null ? Quantity is null : SavedMealSnapshot.ValidText(Serving) && Quantity is double amount &&
            double.IsFinite(amount) && amount > 0) && Nutrition is { IsFinite: true } &&
        (Oxalate is null || double.IsFinite(Oxalate.Value));

    public static SavedMealTransferFood Create(string name, string? serving, double? quantity,
        DiaryTransferNutrition nutrition, double? oxalate = null) =>
        string.IsNullOrWhiteSpace(serving) || quantity is null || (serving == UnspecifiedPortion && quantity == 1)
            ? new(name, null, null, nutrition, oxalate)
            : new(name, serving, quantity, nutrition, oxalate);

    public string Display => $"{Name}\n{Portion} · {(Nutrition.Calories is double kcal ? $"{kcal:0.##} kcal" : "Calories unavailable")}";

    private string Portion => Quantity switch
    {
        null => "Portion unspecified",
        double grams when Serving == "g" => $"{grams:0.##} g",
        1 => Serving!,
        _ => $"{Quantity:0.##} × {Serving}"
    };
}

public sealed record SavedMealSnapshot(string Name, string SourceMeal, SavedMealTransferFood[] Foods)
{
    public const int MaxTextLength = 8192;

    internal bool IsValid => ValidText(Name) && ValidText(SourceMeal) && Foods is { Length: > 0 } &&
        Foods.All(food => food is { IsValid: true });

    internal static bool ValidText(string? text) => text is { Length: <= MaxTextLength } &&
        !string.IsNullOrWhiteSpace(text) && !text.Contains('\0');

    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this, AndroidDiaryJsonContext.Default.SavedMealSnapshot)));
}

public sealed record SavedMealTransfer(Guid Id, Guid Revision, SavedMealSnapshot Meal)
{
    internal bool IsValid => Id != Guid.Empty && Revision != Guid.Empty && Meal is { IsValid: true };
}

public enum SavedMealChangeKind { Add, Update, Link }

public sealed record SavedMealChange(SavedMealTransfer Incoming, SavedMealChangeKind Kind, string DestinationName,
    SavedMealSnapshot? Local = null, long? LocalId = null);

public sealed record SavedMealChoice(SavedMealChange Change, bool UseIncoming);

public sealed record SavedMealComparisonRow(string Label, string Local, string Incoming)
{
    internal static void AddNutrientChanges(List<SavedMealComparisonRow> rows, SavedMealTransferFood? previous, SavedMealTransferFood? next)
    {
        if (previous is null || next is null || previous.Name != next.Name || previous == next)
            return;
        foreach (var (label, unit, read) in DiaryTransferNutrition.Fields)
            Add(label, unit, read(previous.Nutrition), read(next.Nutrition));
        Add("Oxalate", "mg", previous.Oxalate, next.Oxalate);

        void Add(string label, string unit, double? before, double? after)
        {
            if (before != after)
                rows.Add(new(label, DiaryTransferNutrition.DisplayAmount(before, unit), DiaryTransferNutrition.DisplayAmount(after, unit)));
        }
    }
}

public sealed class SavedMealReviewItem(SavedMealChange change, string local, string incoming, bool useIncoming)
{
    public SavedMealChange Change { get; } = change;
    public string Name => Change.Incoming.Meal.Name;
    public string[] Options { get; } = change.Kind switch
    {
        SavedMealChangeKind.Link => ["Skip this meal", "Link existing meal"],
        SavedMealChangeKind.Add => ["Skip this meal", change.DestinationName == change.Incoming.Meal.Name
            ? $"Add to {local}" : $"Add as {change.DestinationName}"],
        _ => [$"Keep {local}", change.DestinationName == change.Incoming.Meal.Name
            ? $"Use {incoming}" : $"Save as {change.DestinationName}"]
    };
    public int SelectedIndex { get; set; } = useIncoming ? 1 : 0;

    public SavedMealComparisonRow[] Comparison
    {
        get
        {
            var before = Change.Local;
            var after = Change.Incoming.Meal;
            var rows = new List<SavedMealComparisonRow>
            {
                new("Meal name", before?.Name ?? "—", after.Name),
                new("Meal group", before?.SourceMeal ?? "—", after.SourceMeal)
            };
            if (Change.DestinationName != after.Name)
                rows.Add(new("Save as", "—", Change.DestinationName));
            int count = Math.Max(before?.Foods.Length ?? 0, after.Foods.Length);
            for (int index = 0; index < count; index++)
            {
                var previous = before?.Foods.ElementAtOrDefault(index);
                var next = after.Foods.ElementAtOrDefault(index);
                rows.Add(new($"Food {index + 1}", previous?.Display ?? "—", next?.Display ?? "—"));
                SavedMealComparisonRow.AddNutrientChanges(rows, previous, next);
            }
            return rows.ToArray();
        }
    }
}
