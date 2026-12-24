using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record DiaryNutrient(int Id, string Name, string Unit, Func<Nutrition, double?> Read, string? ShortName = null)
{
    internal static IReadOnlyList<DiaryNutrient> Macros { get; } =
    [
        new(0, "Protein", "g", food => food.Protein),
        new(0, "Carbs", "g", food => food.Carbs),
        new(0, "Fat", "g", food => food.Fat)
    ];

    internal static IReadOnlyList<DiaryNutrient> Optional { get; } =
    [
        new(1, "Sodium", "mg", AdvisorNutrient.Sodium.Read),
        new(2, "Saturated fat", "g", AdvisorNutrient.SaturatedFat.Read, "Sat. fat"),
        new(3, "Cholesterol", "mg", food => food.Details.Cholesterol),
        new(4, "Potassium", "mg", AdvisorNutrient.Potassium.Read),
        new(5, "Phosphorus", "mg", AdvisorNutrient.Phosphorus.Read),
        new(6, "Fibre", "g", food => food.Details.Fiber),
        new(7, "Total sugars", "g", food => food.Details.TotalSugars),
        new(8, "Added sugars", "g", food => food.Details.AddedSugars),
        new(9, "Trans fat", "g", food => food.Details.TransFat),
        new(10, "Calcium", "mg", food => food.Details.Calcium),
        new(11, "Iron", "mg", food => food.Details.Iron),
        new(12, "Magnesium", "mg", food => food.Details.Magnesium),
        new(13, "Zinc", "mg", food => food.Details.Zinc),
        new(14, "Selenium", "mcg", food => food.Details.Selenium),
        new(15, "Vitamin D", "mcg", food => food.Details.VitaminD),
        new(16, "Vitamin C", "mg", food => food.Details.VitaminC),
        new(17, "Vitamin B12", "mcg", food => food.Details.VitaminB12),
        new(18, "Total folate", "mcg", food => food.Details.TotalFolate),
        new(19, "Copper", "mg", food => food.Details.Copper),
        new(20, "Manganese", "mg", food => food.Details.Manganese)
    ];
}

internal sealed record DiaryNutrientTotal(DiaryNutrient Nutrient, LoggedNutrient Logged)
{
    internal NutrientBalance? Balance { get; init; }
    internal DailyNutrientTarget? DailyTarget { get; init; }
    internal string? Contribution => Balance is { } day
        ? new NutrientBalance(day.Field, null, Logged.KnownTotal, Logged.KnownEntries, Logged.EntryCount).ShareOf(day)
        : null;
    internal string Name => Nutrient.ShortName ?? Nutrient.Name;
    internal string Amount => Logged.EntryCount > 0 && Logged.Subtotal is double value
        ? DiaryTargets.Format(value, Nutrient.Unit) : "—";
    internal string? Coverage => Logged.EntryCount == 0 || Logged.IsComplete ? null
        : $"{Logged.KnownEntries:N0}/{Logged.EntryCount:N0} with data";
    internal string? DailyStatus => Balance switch
    {
        { Complete: true, Target: not null } complete => complete.Status,
        { OverLimit: true } => "Already over limit",
        _ => null
    };
    internal string Description => $"{Nutrient.Name}. " + (Logged.Subtotal is double value && Logged.EntryCount > 0
        ? $"{(Logged.IsComplete ? "" : "Known subtotal ")}{DiaryTargets.Format(value, Nutrient.Unit)}." : "Amount unavailable.")
        + (Coverage is null ? "" : $" {Logged.KnownEntries:N0} of {Logged.EntryCount:N0} foods with data.");

    internal string DailyDescription => string.Join(" ", new[] { Description, DailyTarget?.Description, DailyStatus }
        .Where(text => !string.IsNullOrEmpty(text)));

    internal static DiaryNutrientTotal[] ForFoods(IEnumerable<DiaryEntry> foods, IEnumerable<DiaryNutrient> nutrients) =>
        nutrients.Select(nutrient => new DiaryNutrientTotal(nutrient, LoggedNutrient.ForDay(foods, nutrient.Read))).ToArray();
}
