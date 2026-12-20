using System.Text.RegularExpressions;

namespace CalorieContext.Core;

public enum PortionHealthStatus { WithinTarget, Unknown, Review, OverTarget, LabelWarning }

public readonly record struct PortionBudget(double Projected, double Remaining, PortionHealthStatus Status);

public sealed record PortionHealthCheck(string Condition, PortionHealthStatus Status, string Label, string Reason,
    IReadOnlyList<string> Calculations, IReadOnlyList<HealthNote> Guidance)
{
    public bool AllowsTriggerMark { get; init; }
    public bool HighlightInSummary { get; init; }
}

public static partial class HealthAdvisor
{
    // A diary budgeting cue based on the share of the remaining target this portion uses.
    public const double PortionReviewFraction = 0.80;

    public static IReadOnlyList<PortionHealthCheck> CheckPortion(HealthProfile profile, HealthNutrition? logged,
        HealthNutrition portion, string foodName, bool personalTrigger, FoodSafetyEvidence? product = null,
        MealCarbohydrates? meal = null)
    {
        if (!profile.Enabled) return [];

        var notes = Evaluate(profile, nutrition: null, foodName: foodName);
        var checks = new List<PortionHealthCheck>();
        var saturatedFat = CheckBudget("saturated fat", "g", portion.SaturatedFat, logged?.SaturatedFat, profile.SaturatedFatBudget);
        var sodium = CheckBudget("sodium", "mg", portion.Sodium, logged?.Sodium, profile.SodiumBudget);
        string? ingredients = portion.Evidence?.Ingredients;
        var (declared, advisory) = FoodSafety.IngredientLabel(portion.Evidence ?? product?.Label);
        bool alcoholic = (profile.Liver || profile.Gout || profile.Hyperlipidemia) && FoodSafety.IsAlcoholicDrink(product);
        string? syrup = profile.Liver || profile.Gout ? FoodSafety.AddedSugarIngredient(declared) : null;
        bool highAddedSugar = (profile.Liver || profile.Hyperlipidemia) && ServingWarnings(portion).Any(warning => warning.Nutrient == "added sugar");
        string? triggerCondition = profile.Digestive ? DigestionTopic : profile.Ibs ? IbsTopic : profile.Ibd ? IbdTopic
            : profile.Reflux ? RefluxTopic : profile.LactoseIntolerance ? LactoseTopic : null;

        if (profile.Liver)
        {
            string sugar = Known(portion.AddedSugars) ? $"Added sugar {PortionAmount(portion.AddedSugars!.Value, "g")}" : "Added sugar unknown";
            string? cue = alcoholic ? "Alcoholic beverage" : highAddedSugar ? "Review added sugars" : syrup is not null ? "Review added-sugar source" : null;
            var status = IncludeReview(saturatedFat.Status, cue);
            Add(LiverTopic, Liver, status, status == PortionHealthStatus.Review && cue is not null ? cue : BudgetLabel(status, "saturated fat"),
                JoinReasons(saturatedFat.Reason, sugar, alcoholic ? "Catalog identifies an alcoholic drink" : null, IngredientReason(syrup)), saturatedFat);
        }

        if (profile.Stones)
        {
            string? missingCheck = profile.Stone switch
            {
                StoneType.CalciumOxalate when !Known(portion.Oxalate) => "Oxalate unknown",
                StoneType.CalciumOxalate => null,
                StoneType.UricAcid => "Purines unknown",
                StoneType.CalciumPhosphate => null,
                StoneType.Cystine => "Fluid plan needed",
                StoneType.Other => "Stone-specific plan needed",
                _ => "Stone type unknown"
            };
            Match? labelIngredient = profile.Stone == StoneType.CalciumOxalate && !string.IsNullOrWhiteSpace(ingredients)
                ? FindOxalateIngredient(ingredients) : null;
            Match? ingredient = profile.Stone == StoneType.CalciumOxalate
                ? labelIngredient ?? FindOxalateIngredient(foodName) : null;

            PortionHealthStatus stoneStatus = sodium.Status;
            if (ingredient is not null && stoneStatus < PortionHealthStatus.Review)
                stoneStatus = PortionHealthStatus.Review;
            if (missingCheck is not null && stoneStatus < PortionHealthStatus.Unknown)
                stoneStatus = PortionHealthStatus.Unknown;

            string label = stoneStatus switch
            {
                PortionHealthStatus.Review when ingredient is not null => "Review ingredient",
                PortionHealthStatus.Unknown when missingCheck is not null => missingCheck,
                _ => BudgetLabel(stoneStatus, "sodium")
            };
            var reasons = new List<string>();
            if (ingredient is not null)
                reasons.Add(labelIngredient is not null ? $"Ingredient list mentions {ingredient.Value}" : $"Food name mentions {ingredient.Value}");
            reasons.Add(sodium.Reason);
            if (Known(portion.Oxalate)) reasons.Add($"Estimated oxalate {PortionAmount(portion.Oxalate!.Value, "mg")}");
            if (missingCheck is not null && label != missingCheck) reasons.Add(missingCheck);
            Add(StonesTopic, Stones, stoneStatus, label, string.Join(" · ", reasons), sodium);
        }

        if (profile.Cardiovascular)
        {
            var leading = saturatedFat.Status > sodium.Status ? saturatedFat : sodium;
            string label = leading.Status == PortionHealthStatus.WithinTarget
                ? "Within sodium and saturated fat targets"
                : BudgetLabel(leading.Status, leading.Nutrient);
            Add(HeartTopic, Heart, leading.Status, label, leading.Reason, sodium, saturatedFat);
        }

        if (profile.Diabetes)
        {
            var carbs = CheckBudget("total carbs", "g", portion.Carbohydrates, logged?.Carbohydrates, profile.CarbohydrateBudget);
            if (meal is not null && ValidTarget(profile.MealCarbohydrateBudget))
            {
                var selected = CheckBudget("total carbs", "g", portion.Carbohydrates, meal.Logged, profile.MealCarbohydrateBudget, $"{meal.Meal} meal");
                bool compareDaily = ValidTarget(profile.CarbohydrateBudget);
                bool useMeal = !compareDaily || selected.Status >= carbs.Status;
                var leading = useMeal ? selected : carbs;
                Add(DiabetesTopic, Diabetes, leading.Status, BudgetLabel(leading.Status, useMeal ? "meal carb" : "carb"),
                    JoinReasons($"{meal.Meal} · {selected.Reason}", compareDaily ? $"Day · {carbs.Reason}" : null),
                    compareDaily ? [selected, carbs] : [selected]);
            }
            else
                Add(DiabetesTopic, Diabetes, carbs.Status, BudgetLabel(carbs.Status, "carb"), carbs.Reason, carbs);
        }

        if (profile.HighBloodPressure)
            Add(BloodPressureTopic, BloodPressure, sodium.Status, BudgetLabel(sodium.Status, "sodium"), sodium.Reason, sodium);

        if (profile.Digestive)
            Add(DigestionTopic, Digestion, personalTrigger ? PortionHealthStatus.Review : PortionHealthStatus.Unknown,
                personalTrigger ? "Personal trigger" : "Tolerance unknown",
                personalTrigger ? "You marked this food as a trigger." : "Your tolerance for this food is unknown.");

        if (profile.Reflux)
            AddTolerance(RefluxTopic, Reflux, FoodSafety.ListedIngredient(RefluxIngredients,
                portion.Evidence?.FromCatalogIdentity == true ? ingredients : declared));

        if (profile.LactoseIntolerance)
            AddTolerance(LactoseTopic, Lactose, FindLactoseIngredient(portion.Evidence?.FromCatalogIdentity == true ? ingredients : declared));

        if (profile.Hyperlipidemia)
        {
            string? transFat = FoodSafety.IndustrialTransFatIngredient(declared);
            string? cue = transFat is not null ? "Industrial trans fat source" : highAddedSugar ? "Review added sugars" : alcoholic ? "Alcoholic beverage" : null;
            var status = IncludeReview(saturatedFat.Status, cue);
            Add(LipidsTopic, Heart, status, status == PortionHealthStatus.Review && cue is not null ? cue : BudgetLabel(status, "saturated fat"),
                JoinReasons(saturatedFat.Reason, IngredientReason(transFat), alcoholic ? "Catalog identifies an alcoholic drink" : null,
                    $"Added sugar {Amount(portion.AddedSugars, "g")}", $"Total fiber {Amount(portion.Fiber, "g")}"), saturatedFat);
        }

        if (profile.Gout)
        {
            string? purineIngredient = FoodSafety.ListedIngredient(PurineSources, declared);
            string? purine = IngredientReason(purineIngredient);
            if (purine is null && product?.IsGeneric == true && !PurineNameExclusion.IsMatch(foodName))
            {
                var namedSource = PurineSources.Match(foodName);
                if (namedSource.Success) purine = $"Catalog identifies {namedSource.Value}";
                else if (OffalCategory.IsMatch(product.Category ?? "") || OffalCategory.IsMatch(foodName))
                    purine = "Catalog identifies an organ-meat record";
            }
            string? cue = alcoholic ? "Review alcohol" : purine is not null ? "Review purine source" : syrup is not null ? "Review added-sugar source" : null;
            Add(GoutTopic, GoutSource, IncludeReview(PortionHealthStatus.Unknown, cue), cue ?? "Purine amount unknown",
                JoinReasons(alcoholic ? "Catalog identifies an alcoholic drink" : null, purine, IngredientReason(syrup), "Purine amount unknown"));
        }

        if (profile.Ibs)
        {
            string? fodmap = FoodSafety.ListedIngredient(FodmapSources, declared);
            string? cue = personalTrigger ? "Personal problem food" : fodmap is not null ? "Review FODMAP ingredient" : null;
            Add(IbsTopic, IbsSource, IncludeReview(PortionHealthStatus.Unknown, cue), cue ?? "Tolerance unknown",
                JoinReasons(personalTrigger ? "You marked this food as a trigger" : null, IngredientReason(fodmap),
                    fodmap is null ? "Use your own symptom observations" : "The FODMAP amount for this portion is unknown"));
        }

        if (profile.Ibd)
            Add(IbdTopic, IbdSource, personalTrigger ? PortionHealthStatus.Review : PortionHealthStatus.Unknown,
                personalTrigger ? "Personal problem food" : "Check your nutrition plan",
                personalTrigger ? "You marked this food as a trigger." : "Food tolerance may change during a flare. Use your care team's advice for this portion.");

        if (profile.ChronicKidneyDisease)
        {
            var potassium = CheckBudget("potassium", "mg", portion.Potassium, logged?.Potassium, profile.KidneyPotassiumBudget);
            var phosphorus = CheckBudget("phosphorus", "mg", portion.Phosphorus, logged?.Phosphorus, profile.KidneyPhosphorusBudget);
            var budgets = new List<BudgetCheck> { potassium, phosphorus };
            if (ValidTarget(profile.SodiumBudget)) budgets.Add(sodium);
            var protein = ValidTarget(profile.KidneyProteinBudget)
                ? CheckBudget("protein", "g", portion.Protein, logged?.Protein, profile.KidneyProteinBudget) : null;
            if (protein is not null) budgets.Add(protein);

            var leading = budgets.OrderByDescending(budget => budget.Status).First();
            string? potassiumSalt = FoodSafety.ListedIngredient(PotassiumSalt, declared);
            string? phosphate = FoodSafety.ListedIngredient(PhosphateAdditive, declared);
            string? cue = potassiumSalt is not null || phosphate is not null ? "Review kidney-related additives" : null;
            var status = IncludeReview(leading.Status, cue);
            Add(KidneyTopic, KidneySource, status, status switch
            {
                PortionHealthStatus.OverTarget => BudgetLabel(status, leading.Nutrient),
                PortionHealthStatus.Review => cue ?? BudgetLabel(status, leading.Nutrient),
                PortionHealthStatus.WithinTarget => "Within selected kidney targets",
                _ when !Known(portion.Potassium) && !Known(portion.Phosphorus) => "Potassium and phosphorus unknown",
                _ when !Known(portion.Potassium) => "Potassium unknown",
                _ when !Known(portion.Phosphorus) => "Phosphorus unknown",
                _ => "Check kidney nutrient targets"
            }, JoinReasons(potassium.Reason, phosphorus.Reason, sodium.Reason,
                protein?.Reason ?? $"Protein {Amount(portion.Protein, "g")}", IngredientReason(potassiumSalt),
                IngredientReason(phosphate)), budgets.ToArray());
        }

        if (profile.Allergens != FoodAllergens.None)
        {
            var matches = CheckAllergens(profile.Allergens, declared, advisory);
            var status = matches.Declared.Length > 0 ? PortionHealthStatus.LabelWarning : matches.Advisory.Length > 0
                ? PortionHealthStatus.Review : PortionHealthStatus.Unknown;
            string reason = JoinReasons(matches.Declared.Length > 0 ? $"Listed · {string.Join(", ", matches.Declared)}" : null,
                matches.Advisory.Length > 0 ? $"Advisory · {string.Join(", ", matches.Advisory)}" : null);
            Add(AllergyTopic, AllergySource, status, status switch
            {
                PortionHealthStatus.LabelWarning => "Selected allergen source listed",
                PortionHealthStatus.Review => "Possible allergen cross-contact",
                _ => "Verify current label"
            }, reason.Length > 0 ? reason : declared is null ? "Ingredient list unavailable. Verify the current label." : "Check the current label and preparation for your selected allergens.");
        }

        if (profile.Dysphagia)
            Add(SwallowingTopic, SwallowingSource, PortionHealthStatus.Review, "Verify served texture and thickness",
                SwallowingPlan(profile) + " The preparation and serving texture are unverified.");

        if (profile.Pku)
        {
            string? phenylalanine = FoodSafety.ListedIngredient(PhenylalanineSources, declared);
            Add(PkuTopic, PkuSource, phenylalanine is null ? PortionHealthStatus.Unknown : PortionHealthStatus.LabelWarning,
                phenylalanine is null ? "Phenylalanine amount unknown" : "Phenylalanine source listed",
                JoinReasons(IngredientReason(phenylalanine), "Recorded phenylalanine amount unavailable"));
        }

        return checks;

        void AddTolerance(string condition, HealthReference reference, string? ingredient)
        {
            if (ingredient is not null)
                Add(condition, reference, PortionHealthStatus.Review, "Review ingredient",
                    $"{(portion.Evidence?.FromCatalogIdentity == true ? "Catalog identifies" : "Ingredient list mentions")} {ingredient}");
            else
                Add(condition, reference, PortionHealthStatus.Unknown, "Tolerance unknown",
                    ingredients is null ? "Ingredient list unavailable. Record foods that cause symptoms for you."
                        : "Available information leaves your tolerance unknown.");
        }

        void Add(string condition, HealthReference reference, PortionHealthStatus status, string label, string reason,
            params BudgetCheck[] budgets)
        {
            var calculations = budgets.Select(budget => budget.Calculation ?? budget.Reason).ToArray();
            var guidance = notes.Where(note => note.Topic == condition ||
                (note.Topic == TradeOffs && note.References.Contains(reference))).ToList();
            if (condition == StonesTopic && portion.Evidence?.OxalateSource is HealthReference oxalateSource)
                guidance.Add(Guidance(condition, "Oxalate estimate", "The estimate uses the study sample for the matched food and preparation. Actual values vary.", oxalateSource));
            if (condition == KidneyTopic)
            {
                AddSource("Potassium", portion.Sources?.Potassium);
                AddSource("Phosphorus", portion.Sources?.Phosphorus);
            }
            if ((condition == RefluxTopic || condition == LactoseTopic || condition == StonesTopic) && ingredients is not null)
            {
                string message = $"{(portion.Evidence?.FromCatalogIdentity == true ? "Catalog food" : "Ingredient list")}: {ingredients}";
                guidance.Add(portion.Evidence?.LabelSource is HealthReference labelSource
                    ? Guidance(condition, "Food label", message, labelSource)
                    : new HealthNote(condition, "Food label", message));
            }
            if (condition is AllergyTopic or PkuTopic or KidneyTopic or IbsTopic or GoutTopic or LipidsTopic &&
                product is not null && portion.Evidence is FoodHealthEvidence evidence && status >= PortionHealthStatus.Review)
            {
                string record = JoinReasons(evidence.FromUserLabel ? "Package ingredients entered by you" : product.CatalogSource,
                    product.MarketCountry, product.Published is null ? null : $"Published {product.Published}");
                guidance.Add(evidence.LabelSource is HealthReference source ? Guidance(condition, "Product record", record, source)
                    : new HealthNote(condition, "Product record", record));
            }
            checks.Add(new(condition, status, label, reason, calculations, guidance)
            {
                AllowsTriggerMark = condition == triggerCondition,
                HighlightInSummary = condition is AllergyTopic or SwallowingTopic or PkuTopic
            });

            void AddSource(string nutrient, NutrientSource? source)
            {
                if (source is null) return;
                string message = $"{nutrient} · {source.Title}";
                guidance.Add(source.AsReference() is HealthReference link
                    ? Guidance(condition, "Reported nutrient source", message, link)
                    : new HealthNote(condition, "Reported nutrient source", message));
            }
        }
    }

    private static string JoinReasons(params string?[] reasons) => string.Join(" · ", reasons.OfType<string>());
    private static string? IngredientReason(string? ingredient) => ingredient is null ? null : $"Ingredient list mentions “{ingredient}”";
    private static PortionHealthStatus IncludeReview(PortionHealthStatus status, string? cue) =>
        cue is not null && status < PortionHealthStatus.Review ? PortionHealthStatus.Review : status;

    private static Match? FindOxalateIngredient(string description) => new[] { NamedNuts, NamedSpinach, OtherOxalateIngredients }
        .Select(pattern => pattern.Match(description)).FirstOrDefault(match => match.Success);

    private sealed record BudgetCheck(string Nutrient, PortionHealthStatus Status, string Reason, string? Calculation = null);

    private static BudgetCheck CheckBudget(string nutrient, string unit, double? portion, double? logged, double? budget,
        string period = "daily")
    {
        if (!Known(portion))
            return new(nutrient, PortionHealthStatus.Unknown, $"The {nutrient} amount for this food is unknown.");

        double added = portion!.Value;
        string amount = $"Adds {PortionAmount(added, unit)} {nutrient}";
        if (!ValidTarget(budget))
            return new(nutrient, PortionHealthStatus.Unknown, $"{amount} · {(period == "daily" ? "Daily" : period)} {nutrient} target unset");
        if (!Known(logged))
            return new(nutrient, PortionHealthStatus.Unknown, $"{amount} · Some diary entries lack this value");

        double target = budget!.Value;
        double recorded = logged!.Value;
        if (ComparePortionToTarget(recorded, added, target) is not { } comparison)
            return new(nutrient, PortionHealthStatus.Unknown, $"Projected {nutrient} total is outside the supported range.");

        double leftAfter = comparison.Remaining;
        string outcome = leftAfter < 0
            ? $"{PortionAmount(-leftAfter, unit)} over{(added == 0 ? " already" : "")}" : $"{PortionAmount(leftAfter, unit)} left";
        string calculation = $"{nutrient}: {PortionAmount(recorded, unit)} logged + {PortionAmount(added, unit)} in this portion " +
            $"= {PortionAmount(comparison.Projected, unit)} against a {PortionAmount(target, unit)} {period} target.";
        return new(nutrient, comparison.Status, $"{amount} · {outcome}", calculation);
    }

    public static PortionBudget? ComparePortionToTarget(double? logged, double? portion, double? target)
    {
        if (!Known(logged) || !Known(portion) || !ValidTarget(target))
            return null;

        double recorded = logged!.Value;
        double added = portion!.Value;
        double budget = target!.Value;
        double projected = recorded + added;
        if (!double.IsFinite(projected))
            return null;

        double remaining = TargetRemaining(budget, projected);
        var status = PortionHealthStatus.WithinTarget;
        if (remaining < 0)
            status = added > 0 ? PortionHealthStatus.OverTarget : PortionHealthStatus.Review;
        else if (added > 0 && (remaining == 0 || added >= (budget - recorded) * PortionReviewFraction))
            status = PortionHealthStatus.Review;

        return new(projected, remaining, status);
    }

    private static string BudgetLabel(PortionHealthStatus status, string nutrient) => status switch
    {
        PortionHealthStatus.WithinTarget => $"Within {nutrient} target",
        PortionHealthStatus.Review => "Review portion",
        PortionHealthStatus.OverTarget => $"Over {nutrient} target",
        _ => "Unknown"
    };

    private static string PortionAmount(double amount, string unit) => amount is > 0 and < 0.01
        ? $"<{0.01:0.##} {unit}" : $"{amount:0.##} {unit}";
}
