using System.IO;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;

namespace NutritionDiary.Wpf;

public static partial class CatalogUpdater
{
    internal const string AfcdEdition = "Release 3";
    internal const long AfcdRoot = 90_000_000_005;
    internal const string AfcdLicenceUrl = "https://www.foodstandards.gov.au/science-data/monitoringnutrients/afcd/datauserlicenceagreement";
    private const string AfcdWorkbookUrl = "https://www.foodstandards.gov.au/sites/default/files/2025-12/AFCD%20Release%203%20-%20Nutrient%20profiles.xlsx";
    private const string AfcdFoodUrl = "https://www.foodstandards.gov.au/science-data/food-nutrient-databases/afcd/search/food/";
    private static readonly Regex AfcdFoodKey = new(@"^F[0-9]{6}$", RegexOptions.CultureInvariant);

    private sealed record AfcdProfile(string Key, string Name, string Classification, string Unit, double?[] Nutrients,
        double? AddedSugars, double? Potassium, double? Phosphorus);

    private static int ImportAfcd(Writer writer, string path)
    {
        Report(writer.P, "Australia AFCD: reading published gram and millilitre nutrient profiles");
        using var document = SpreadsheetDocument.Open(path, false);
        var workbook = document.WorkbookPart ?? throw new InvalidDataException("The AFCD workbook is missing its contents.");
        var strings = WorkbookStrings(workbook);
        var profiles = new Dictionary<string, AfcdProfile>(StringComparer.Ordinal);
        foreach (var profile in AfcdProfiles(workbook, "All solids & liquids per 100 g", "g", strings, writer.Ct))
        {
            if (!profiles.TryAdd(profile.Key, profile))
                throw new InvalidDataException($"AFCD has repeated gram profiles for {profile.Key}.");
        }
        foreach (var liquid in AfcdProfiles(workbook, "Liquids only per 100 mL", "mL", strings, writer.Ct))
        {
            if (!profiles.TryGetValue(liquid.Key, out var original) || original.Unit != "g" ||
                original.Name != liquid.Name || original.Classification != liquid.Classification)
                throw new InvalidDataException($"AFCD has a conflicting millilitre profile for {liquid.Key}.");
            profiles[liquid.Key] = liquid;
        }

        writer.PrepareReportedNutrients();
        foreach (var profile in profiles.Values)
        {
            long id = Food.AfcdIdBase + Id(profile.Key[1..]);
            writer.Put(AfcdRoot, $"{Food.AfcdSource} — {AfcdEdition}", 110_000_000_000, AfcdCategory(profile.Classification),
                id, profile.Name, "Generic", profile.Nutrients, unit: profile.Unit);
            writer.PutReportedNutrients(id, profile.Potassium, profile.Phosphorus,
                $"FSANZ · AFCD {AfcdEdition} · {profile.Key} · per 100 {profile.Unit}", AfcdFoodUrl + profile.Key, profile.AddedSugars);
        }
        return profiles.Count;
    }

    private static IEnumerable<AfcdProfile> AfcdProfiles(WorkbookPart workbook, string sheetName, string unit,
        string[] strings, CancellationToken cancellation)
    {
        using var rows = WorkbookRows(workbook, sheetName, "AFCD", strings, cancellation).GetEnumerator();
        if (!rows.MoveNext() || !rows.Current.ContainsValue($"{AfcdEdition} - Nutrient profiles (per 100 {unit})"))
            throw new InvalidDataException($"Expected the AFCD {AfcdEdition} table per 100 {unit}.");
        do
        {
            if (!rows.MoveNext()) throw new InvalidDataException($"The AFCD {sheetName} table has no column headings.");
        } while (!rows.Current.ContainsValue("Public Food Key"));

        var columns = WorkbookColumns(rows.Current, "AFCD", "Public Food Key", "Food Name", "Classification",
            "Energy with dietary fibre, equated (kJ)", "Available carbohydrate, with sugar alcohols (g)", "Fat, total (g)",
            "Protein (g)", "Total dietary fibre (g)", "Total saturated fatty acids, equated (g)", "Cholesterol (mg)",
            "Sodium (Na) (mg)", "Total sugars (g)", "Calcium (Ca) (mg)", "Added sugars (g)", "Potassium (K) (mg)", "Phosphorus (P) (mg)");
        while (rows.MoveNext())
        {
            var row = rows.Current;
            string key = Value(row, columns[0]), name = Value(row, columns[1]);
            if (key.Length == 0 && name.Length == 0) continue;
            if (!AfcdFoodKey.IsMatch(key) || name.Length == 0)
                throw new InvalidDataException($"The AFCD {sheetName} table contains an invalid food record.");

            var amounts = columns.Skip(3).Select(column => Number(Value(row, column))).ToArray();
            amounts[0] /= 4.184;
            yield return new(key, name, Value(row, columns[2]), unit, amounts[..Fields.Length], amounts[10], amounts[11], amounts[12]);
        }
    }

    // The first two digits are the AUSNUT food classification's major group.
    private static string AfcdCategory(string classification) => (classification.Length >= 2 ? classification[..2] : classification) switch
    {
        "11" => "Non-alcoholic beverages", "12" => "Cereals and grains", "13" => "Cereal-based dishes",
        "14" => "Fats and oils", "15" => "Fish and seafood", "16" => "Fruit", "17" => "Eggs",
        "18" => "Meat, poultry and game", "19" => "Milk products", "20" => "Dairy and meat substitutes",
        "21" => "Soups", "22" => "Nuts and seeds", "23" => "Savoury sauces and condiments", "24" => "Vegetables",
        "25" => "Legumes and pulses", "26" => "Snack foods", "27" => "Sugar, syrups and jams",
        "28" => "Confectionery and snack bars", "29" => "Alcoholic beverages", "30" => "Special dietary foods",
        "32" => "Infant formula and foods", "33" => "Reptiles, amphibians and insects", _ => "Other foods"
    };
}
