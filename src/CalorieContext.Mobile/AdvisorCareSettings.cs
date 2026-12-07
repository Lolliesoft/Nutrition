using CalorieContext.Core;

namespace CalorieContext.Mobile;

[Flags]
internal enum CareCondition
{
    None = 0, Hyperlipidemia = 1, Gout = 2, Ibs = 4, Ibd = 8, Pku = 16, Dysphagia = 32
}

internal readonly record struct AdvisorCareSettings(CareCondition Conditions, int? FoodLevel, int? DrinkLevel,
    string? Preparation, FoodSafetyPreferences Safety)
{
    internal const int PreparationLimit = 1000;

    internal HealthProfile CreateProfile(double? saturatedFatTarget) => new()
    {
        Hyperlipidemia = Conditions.HasFlag(CareCondition.Hyperlipidemia),
        Gout = Conditions.HasFlag(CareCondition.Gout),
        Ibs = Conditions.HasFlag(CareCondition.Ibs),
        Ibd = Conditions.HasFlag(CareCondition.Ibd),
        Pku = Conditions.HasFlag(CareCondition.Pku),
        Dysphagia = Conditions.HasFlag(CareCondition.Dysphagia),
        IddsiFoodLevel = FoodLevel,
        IddsiDrinkLevel = DrinkLevel,
        SwallowingInstructions = Preparation,
        SaturatedFatBudget = saturatedFatTarget
    };
}
