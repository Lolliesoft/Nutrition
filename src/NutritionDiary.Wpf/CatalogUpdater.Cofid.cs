using System.IO;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;

namespace NutritionDiary.Wpf;

public static partial class CatalogUpdater
{
    internal const long CofidRoot = 90_000_000_004;
    internal const string CofidDatasetUrl = "https://www.gov.uk/government/publications/composition-of-foods-integrated-dataset-cofid";
    const string CofidWorkbookUrl = "https://assets.publishing.service.gov.uk/media/60538b91e90e07527df82ae4/McCance_Widdowsons_Composition_of_Foods_Integrated_Dataset_2021..xlsx";
    static readonly Regex CofidFoodCode = new(@"^[0-9]{2}-[0-9]{3,4}$", RegexOptions.CultureInvariant);

    static int ImportCofid(Writer writer, string path)
    {
        Report(writer.P, "UK CoFID: reading 2021 nutrient tables");
        using var document = SpreadsheetDocument.Open(path, false);
        var workbook = document.WorkbookPart ?? throw new InvalidDataException("The CoFID workbook is missing its contents.");
        var strings = WorkbookStrings(workbook);

        var minerals = new Dictionary<(string Code, string Name), (double? Sodium, double? Calcium, double? Potassium, double? Phosphorus)>();
        using (var inorganic = WorkbookRows(workbook, "1.4 Inorganics", "CoFID", strings, writer.Ct).GetEnumerator())
        {
            if (!inorganic.MoveNext()) throw new InvalidDataException("CoFID is missing the Inorganics column headings.");
            var columns = WorkbookColumns(inorganic.Current, "CoFID", "Sodium (mg)", "Calcium (mg)", "Potassium (mg)", "Phosphorus (mg)");
            while (inorganic.MoveNext())
            {
                var row = inorganic.Current;
                string code = Value(row, "A"), name = Value(row, "B");
                if (!CofidFoodCode.IsMatch(code) || name.Length == 0) continue;
                if (!minerals.TryAdd((code, name), (Number(Value(row, columns[0])), Number(Value(row, columns[1])),
                        Number(Value(row, columns[2])), Number(Value(row, columns[3])))))
                    throw new InvalidDataException($"CoFID has repeated mineral data for {code}, {name}.");
            }
        }

        using var proximates = WorkbookRows(workbook, "1.3 Proximates", "CoFID", strings, writer.Ct).GetEnumerator();
        if (!proximates.MoveNext()) throw new InvalidDataException("CoFID is missing the Proximates column headings.");
        var macros = WorkbookColumns(proximates.Current, "CoFID", "Energy (kcal) (kcal)", "Fat (g)", "Protein (g)",
            "AOAC fibre (g)", "Satd FA /100g fd (g)", "Cholesterol (mg)");
        writer.PrepareReportedNutrients();
        var imported = new HashSet<long>();
        while (proximates.MoveNext())
        {
            var row = proximates.Current;
            string code = Value(row, "A"), name = Value(row, "B"), group = Value(row, "D");
            if (!CofidFoodCode.IsMatch(code) || name.Length == 0) continue;
            // The official workbook uses one code for two names. Keep distinct records and match both fields.
            long id = Food.CofidIdBase + Hash(code + "\0" + name, 4);
            if (!imported.Add(id)) throw new InvalidDataException($"CoFID has a repeated or conflicting record for {code}, {name}.");
            var amounts = minerals.GetValueOrDefault((code, name));
            // CoFID carbohydrate and sugars are expressed as monosaccharide equivalents.
            // They cannot populate the comparable totals in the existing Nutrition Facts model.
            double?[] values = [Number(Value(row, macros[0])), null, Number(Value(row, macros[1])),
                Number(Value(row, macros[2])), Number(Value(row, macros[3])), Number(Value(row, macros[4])),
                Number(Value(row, macros[5])), amounts.Sodium, null, amounts.Calcium];
            if (values.All(value => value is null) && amounts.Potassium is null && amounts.Phosphorus is null)
            {
                imported.Remove(id);
                continue;
            }
            string unit = group.StartsWith('Q') ? "mL" : "g";
            writer.Put(CofidRoot, "UK CoFID 2021", 100_000_000_000, CofidCategory(group), id, name, "Generic", values, unit: unit);
            writer.PutReportedNutrients(id, amounts.Potassium, amounts.Phosphorus,
                $"UK CoFID 2021 · Food code {code} · {name}", CofidDatasetUrl);
            if (imported.Count % 500 == 0) Report(writer.P, $"UK CoFID: {imported.Count:N0} foods processed", log: false);
        }
        return imported.Count;
    }

    static string CofidCategory(string group) => group switch
    {
        "MAA" => "Bacon and ham",
        "MG" => "Offal and organ meats",
        _ => group.FirstOrDefault() switch
        {
            'A' => "Cereals and cereal products", 'B' => "Milk and dairy products", 'C' => "Eggs and egg dishes",
            'D' => "Vegetables and legumes", 'F' => "Fruit", 'G' => "Nuts and seeds", 'H' => "Herbs and spices",
            'J' => "Fish and seafood", 'M' => "Meat and meat products", 'O' => "Fats and oils",
            'P' => "Non-alcoholic drinks", 'Q' => "Alcoholic beverages", 'S' => "Confectionery and snacks",
            'W' => "Soups and sauces", _ => "Other foods"
        }
    };
}
