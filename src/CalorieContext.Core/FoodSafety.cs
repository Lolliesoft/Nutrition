using System.Text.RegularExpressions;

namespace CalorieContext.Core;

[Flags]
public enum IngredientWatch { None = 0, Red40 = 1, HighFructoseCornSyrup = 2, Aspartame = 4 }

public readonly record struct FoodSafetyPreferences(bool AlcoholicBeverages = false, bool ProcessedMeat = false,
    bool FdaAdditiveNotices = false, IngredientWatch Watch = IngredientWatch.None)
{
    public bool CeliacDisease { get; init; }
    public bool CaffeineSleep { get; init; }
    public bool PartiallyHydrogenatedOils { get; init; }

    public bool Enabled => AlcoholicBeverages || ProcessedMeat || FdaAdditiveNotices || Watch != IngredientWatch.None ||
        CeliacDisease || CaffeineSleep || PartiallyHydrogenatedOils;
}

public sealed record FoodSafetyEvidence(string ProductName, string CatalogSource, string? Category,
    string? MarketCountry, string? Published, FoodHealthEvidence Label)
{
    public double? AddedSugars { get; init; }
    public bool IsGeneric { get; init; }
}

public sealed record FoodSafetyAlert(string Title, string Evidence, string Explanation, bool Review, HealthReference Reference);

public sealed record FoodSafetyAssessment(IReadOnlyList<FoodSafetyAlert> Alerts, bool IngredientListUnavailable,
    FoodSafetyEvidence Evidence)
{
    public IReadOnlyList<HealthNote> Notes()
    {
        var notes = Alerts.Select(alert => new HealthNote("Food safety", alert.Title, $"{alert.Evidence} {alert.Explanation}")
        {
            References = [alert.Reference]
        }).ToList();
        if (IngredientListUnavailable)
            notes.Add(new("Food safety", "Ingredient list unavailable", "Check the current package or enter its ingredients through Food label."));

        if (Alerts.Count > 0)
        {
            List<string> details = [Evidence.CatalogSource];
            if (Evidence.MarketCountry is { Length: > 0 } market) details.Add($"Catalog market {market}");
            if (Evidence.Published is { Length: > 0 } published) details.Add($"Published {published}");
            if (Evidence.Label.FromUserLabel) details.Add("Package ingredients entered by you");
            notes.Add(new("Product record", "Information", string.Join(" · ", details))
            {
                References = Evidence.Label.LabelSource is HealthReference source ? [source] : []
            });
        }
        return notes;
    }
}

public static partial class FoodSafety
{
    private static readonly HealthReference AlcoholSource = new("National Cancer Institute · Alcohol and cancer risk",
        "https://www.cancer.gov/about-cancer/causes-prevention/risk/alcohol/alcohol-fact-sheet");
    private static readonly HealthReference ProcessedMeatSource = new("WHO / IARC · Processed meat and cancer",
        "https://www.who.int/news-room/questions-and-answers/item/cancer-carcinogenicity-of-the-consumption-of-red-meat-and-processed-meat");

    private static readonly HashSet<string> BeverageCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Alcohol", "Alcoholic Beverages", "Alcoholic beverages and mixes", "Beer", "Beers", "Beer, Ale", "Wine", "Wines",
        "Cider, Wine", "Liqueurs", "Liquors", "Spirits", "Liquors, Coolers, Cocktails", "Cocktails"
    };
    private static readonly HashSet<string> MeatCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Bacon", "Bacon, Sausages & Ribs", "Frozen Bacon, Sausages & Ribs", "Hot Dogs", "Ham", "Ham/Cold Meats",
        "Deli & Luncheon Meats", "Deli and Lunch Meats", "Deli Meat", "Sausages and Luncheon Meats", "Sausages", "Sausages, Franks",
        "Sausages, Hotdogs & Brats", "Frozen Sausages, Hotdogs & Brats", "Sausages/Smallgoods", "Salami / Cured Meat",
        "Meat/Poultry/Other Animals Sausages - Prepared/Processed", "Beef Sausages - Prepared/Processed", "Pork Sausages - Prepared/Processed",
        "Lamb, Veal, Pork, Ham, Bacon", "Pork Products", "Pork - Prepared/Processed", "Beef Products", "Poultry Products",
        "Turkey", "Chicken", "Jerky & Dried Meats"
    };

    private static readonly Regex BeverageName = Words(@"alcoholic (?:drink|beverage|cider|seltzer)|hard (?:cider|seltzer)|beer|ale|ipa|lager|pilsner|stout|porter|wine|sangria|champagne|prosecco|merlot|chardonnay|cabernet(?: sauvignon)?|riesling|pinot noir|whisk(?:e)?y|bourbon|vodka|rum|gin|tequila|brandy|liqueur|sake|vermouth|mead|cocktail");
    private static readonly Regex BeverageExclusion = Words(@"non[ -]?alcoholic|non[ -]?alc|alcohol[ -]?free|zero[ -]?(?:alcohol|proof)|dealcoholi[sz]ed|no alcohol|0[.,]0+|root beer|ginger beer|vinegar|cooking wine|mix(?:er|es|ers)?|tonic|mock[ -]?tails?|kombucha|extract|flavou?ring|flavou?red|bitters|sauce|glaze|marinade|batter|cheese|candy|chocolate|dressing|vinaigrette");
    private static readonly Regex ZeroPercent = new(@"\b(?<!\d[.,])0+\s*%", Options);
    private static readonly Regex MeatName = Words(@"bacon|salami|pepperoni|bologna|prosciutto|pastrami|corned beef|(?:beef|pork|turkey|chicken|bison|venison) jerky|hot\s?dogs?|frankfurters?|franks|wieners?");
    private static readonly Regex HamName = Words("ham");
    private static readonly Regex FreshCut = Words(@"fresh|raw");
    private static readonly Regex SausageName = Words(@"sausages?|bratwurst|chorizo|longaniza");
    private static readonly Regex SausageProcess = Words(@"cured|smoked|dried|fermented");
    private static readonly Regex MeatExclusion = Words(@"plant[ -]based|meatless|meat[ -]free|vegan|vegetarian|imitation|alternative|substitute|tofu|tempeh|seitan|faux|(?:mushroom|shiitake|coconut|eggplant|carrot|seaweed|rice paper) bacon|uncured raw|fresh ham|raw ham|flavou?ring|flavou?red|seasoning|crackers?|chips?|dips?|soups?|broth|salad|sauce|sandwich|pizza|pasta|spread|wraps?|dressing|entree|meal|burger|macaroni|breakfast bowl");

    private static readonly Regex NegativePrefix = Words(@"no|without|free\s+(?:of|from)");
    private static readonly Regex NegativeSuffix = new(@"^\s*[-–—]?\s*(?:free|absent|removed|omitted|not\s+(?:added|present|used))\b", Options);
    private static readonly Regex IngredientHeading = new(@"\bingredients\s*:\s*", Options);
    private static readonly Regex AdvisoryHeading = Words(@"may\s+contain|contains?\s+traces?\s+of|(?:made|packed|manufactured|processed)\s+(?:in|on)\s+(?:a\s+)?(?:shared\s+)?(?:facility|equipment)|shared\s+(?:equipment|facility)");
    private static readonly char[] LabelBreaks = [',', ';', '.', '\n', '\r'];

    private static readonly IngredientRule HighFructoseCornSyrup = new(IngredientWatch.HighFructoseCornSyrup,
        "High-fructose corn syrup listed", Words(@"high[\s-]+fructose[\s-]+corn[\s-]+syrup|hfcs"),
        "This sweetener counts toward added sugars. Use the reported added sugars for the portion.",
        new("FDA · High-fructose corn syrup", "https://www.fda.gov/food/food-additives-petitions/high-fructose-corn-syrup-questions-and-answers"));

    private static readonly IngredientRule UnreportedAddedSugar = HighFructoseCornSyrup with
    {
        Title = "High-fructose corn syrup listed · Added sugar amount unknown",
        Explanation = "This sweetener counts toward added sugars. Check the package for the grams per serving and enter them through Food label. The FDA benchmark for high added sugars is 10 g per serving (20% Daily Value).",
        Reference = new("FDA · Added sugars on the Nutrition Facts label", "https://www.fda.gov/food/nutrition-facts-label/added-sugars-nutrition-facts-label")
    };

    private static readonly IngredientRule[] WatchRules =
    [
        new(IngredientWatch.Red40, "Red 40 listed", Words(@"red[\s-]*(?:no\.?\s*|#\s*)?40|allura\s+red(?:\s+ac)?|e[\s-]*129"),
            "This color is on your watch list. The FDA lists Allura Red AC under its authorized color additives.",
            new("FDA · Red No. 40", "https://www.hfpappexternal.fda.gov/scripts/fdcc/index.cfm?id=FDCRed40&set=ColorAdditives")),
        HighFructoseCornSyrup,
        new(IngredientWatch.Aspartame, "Aspartame listed", Words(@"aspartame|e[\s-]*951"),
            "IARC classified aspartame as possibly carcinogenic with limited evidence in humans. The WHO/FAO expert committee retained its acceptable daily intake.",
            new("WHO · Aspartame assessment", "https://www.who.int/news/item/14-07-2023-aspartame-hazard-and-risk-assessment-results-released"))
    ];

    private static readonly IngredientRule[] FdaRules =
    [
        new(IngredientWatch.None, "Red 3 listed · U.S. FDA notice", Words(@"red[\s-]*(?:no\.?\s*|#\s*)?3|erythrosine|e[\s-]*127"),
            "The FDA revoked authorization for Red 3 based on cancer findings at high exposures in male rats. The U.S. food reformulation deadline is January 15, 2027. Check the current package for this market.",
            new("FDA · Red No. 3 revocation", "https://www.fda.gov/food/hfp-constituent-updates/fda-revoke-authorization-use-red-no-3-food-and-ingested-drugs")),
        new(IngredientWatch.None, "BVO listed · U.S. FDA notice", Words(@"brominated\s+vegetable\s+oil|bvo"),
            "The FDA withdrew U.S. food authorization for brominated vegetable oil after a safety review that included thyroid effects in rodents at high exposure. The compliance period ended August 2, 2025. Check the current package for this market.",
            new("FDA · Brominated vegetable oil", "https://www.fda.gov/food/food-additives-petitions/brominated-vegetable-oil-bvo"))
    ];

    public static FoodSafetyAssessment Assess(FoodSafetyPreferences preferences, FoodSafetyEvidence evidence) =>
        Assess(preferences, evidence, includeUnreportedAddedSugar: true);

    public static FoodSafetyAssessment Assess(FoodSafetyPreferences preferences, FoodSafetyEvidence evidence,
        bool includeUnreportedAddedSugar)
    {
        List<FoodSafetyAlert> alerts = [];
        bool checksIngredients = preferences.FdaAdditiveNotices || preferences.Watch != IngredientWatch.None ||
            preferences.CeliacDisease || preferences.PartiallyHydrogenatedOils;
        bool addedSugarUnknown = evidence.AddedSugars is not double grams || !double.IsFinite(grams) || grams < 0;
        var (ingredients, advisory) = checksIngredients || preferences.CaffeineSleep || includeUnreportedAddedSugar && addedSugarUnknown
            ? IngredientLabel(evidence.Label) : (null, null);

        if (preferences.CeliacDisease && CheckGluten(ingredients, advisory) is FoodSafetyAlert gluten)
            alerts.Add(gluten);
        string category = CategoryName(evidence.Category);
        string name = NormalizeName(evidence.ProductName);
        if (preferences.AlcoholicBeverages && IsAlcoholicBeverage(name, category, evidence.CatalogSource == "Legacy 2007"))
            alerts.Add(new("Alcoholic beverage · cancer risk", $"Catalog category {category}.",
                "Drinking alcohol raises the risk of several cancers, including breast, liver and colorectal cancer. This record identifies the beverage type. The amount of alcohol in this portion is unknown.", true, AlcoholSource));
        if (preferences.ProcessedMeat && IsProcessedMeat(name, category))
            alerts.Add(new("Processed meat · colorectal cancer risk", $"Catalog category {category} and product name indicate processed meat.",
                "Eating processed meat increases colorectal cancer risk. Risk rises with higher intake over time.", true, ProcessedMeatSource));

        if (preferences.PartiallyHydrogenatedOils && ingredients is not null)
            AddIngredient(PartiallyHydrogenated, review: true);
        if (preferences.CaffeineSleep && CheckCaffeine(ingredients, evidence.Label) is FoodSafetyAlert caffeine)
            alerts.Add(caffeine);

        if (ingredients is not null)
        {
            if (preferences.FdaAdditiveNotices)
                foreach (var rule in FdaRules) AddIngredient(rule, review: IsUnitedStates(evidence.MarketCountry));
            foreach (var rule in WatchRules)
            {
                bool reviewSugar = includeUnreportedAddedSugar && addedSugarUnknown && rule.Watch == IngredientWatch.HighFructoseCornSyrup;
                if (reviewSugar || preferences.Watch.HasFlag(rule.Watch))
                    AddIngredient(reviewSugar ? UnreportedAddedSugar : rule, review: reviewSugar);
            }
        }
        return new(alerts, checksIngredients && ingredients is null, evidence);

        void AddIngredient(IngredientRule rule, bool review)
        {
            if (ListedIngredient(rule.Pattern, ingredients) is string match)
                alerts.Add(new(rule.Title, $"Ingredient list shows “{match}”.", rule.Explanation, review, rule.Reference));
        }
    }

    internal static bool IsAlcoholicDrink(FoodSafetyEvidence? product) => product is not null &&
        IsAlcoholicBeverage(NormalizeName(product.ProductName), CategoryName(product.Category), product.CatalogSource == "Legacy 2007");

    internal static string? AddedSugarIngredient(string? ingredients) => ListedIngredient(HighFructoseCornSyrup.Pattern, ingredients);
    internal static string? IndustrialTransFatIngredient(string? ingredients) => ListedIngredient(PartiallyHydrogenated.Pattern, ingredients);

    private static string NormalizeName(string name) => name.Replace('–', '-').Replace('—', '-').Replace('‑', '-');

    private static bool IsAlcoholicBeverage(string name, string category, bool legacy)
    {
        if (!BeverageCategories.Contains(category) || BeverageExclusion.IsMatch(name) || ZeroPercent.IsMatch(name)) return false;
        return category.Equals("Alcoholic Beverages", StringComparison.OrdinalIgnoreCase) || BeverageName.IsMatch(name)
            || legacy && !category.Equals("Alcohol", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProcessedMeat(string name, string category)
    {
        if (!MeatCategories.Contains(category) || MeatExclusion.IsMatch(name)) return false;
        if (MeatName.IsMatch(name)) return true;
        bool processed = SausageProcess.IsMatch(name);
        if (SausageName.IsMatch(name)) return processed;
        return HamName.IsMatch(name) && !FreshCut.IsMatch(name) && (processed ||
            category.Contains("deli", StringComparison.OrdinalIgnoreCase) || category.Contains("ham", StringComparison.OrdinalIgnoreCase) ||
            category.Contains("luncheon", StringComparison.OrdinalIgnoreCase));
    }

    private static string CategoryName(string? category)
    {
        if (category is null) return "";
        int separator = category.IndexOf(" / ", StringComparison.Ordinal);
        return separator >= 0 && category[..separator] is "Branded foods" or "Foundation foods" or "SR Legacy" or "Survey foods"
            ? category[(separator + 3)..].Trim() : category.Trim();
    }

    private static bool IsUnitedStates(string? market) => market?.Trim().ToUpperInvariant() is "UNITED STATES" or "UNITED STATES OF AMERICA" or "US" or "USA";

    internal static (string? Ingredients, string? Advisory) IngredientLabel(FoodHealthEvidence? label)
    {
        string? ingredients = label?.Ingredients?.Trim();
        if (label?.FromCatalogIdentity == true || string.IsNullOrWhiteSpace(ingredients) ||
            ingredients.ToUpperInvariant() is "N/A" or "NOT AVAILABLE" or "UNKNOWN") return (null, null);
        var heading = IngredientHeading.Match(ingredients);
        if (heading.Success) ingredients = ingredients[(heading.Index + heading.Length)..];
        var advisory = AdvisoryHeading.Match(ingredients);
        string? advisoryText = advisory.Success ? ingredients[advisory.Index..] : null;
        if (advisory.Success) ingredients = ingredients[..advisory.Index];
        return (string.IsNullOrWhiteSpace(ingredients) ? null : ingredients, advisoryText);
    }

    internal static string? ListedIngredient(Regex pattern, string? ingredients)
    {
        if (ingredients is null) return null;
        foreach (Match match in pattern.Matches(ingredients))
        {
            int from = match.Index == 0 ? 0 : ingredients.LastIndexOfAny(LabelBreaks, match.Index - 1) + 1;
            int after = match.Index + match.Length;
            if (NegativePrefix.IsMatch(ingredients.AsSpan(from, match.Index - from)) || NegativeSuffix.IsMatch(ingredients.AsSpan(after))) continue;
            return match.Value;
        }
        return null;
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    internal static Regex Words(string pattern) => new(@"\b(?:" + pattern + @")\b", Options);
    private sealed record IngredientRule(IngredientWatch Watch, string Title, Regex Pattern, string Explanation, HealthReference Reference);
}
