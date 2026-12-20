using CalorieContext.Core;

namespace NutritionDiary.Wpf;
public record Nutrients(double? Calories, double? Carbs, double? Fat, double? Protein, double? Fiber, double? SatFat, double? Cholesterol, double? Sodium, double? Sugar, double? Calcium)
{
    public double? AddedSugars { get; init; }
    public double? Oxalate { get; init; }
    public double? Potassium { get; init; }
    public double? Phosphorus { get; init; }
    public AdditionalDiaryNutrients Additional { get; init; }
    public CalorieContext.Core.NutrientSources? Sources { get; init; }

    public double?[] Values() => [Calories, Carbs, Fat, Protein, Fiber, SatFat, Cholesterol, Sodium, Sugar, Calcium];
    public double?[] DiaryValues() => [.. Values(), AddedSugars, Oxalate, Potassium, Phosphorus];
    public static Nutrients From(double?[] a) => new(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8],a[9]);
    public Nutrients Scale(double factor) => From(Values().Select(value => value * factor).ToArray()) with
    {
        AddedSugars = AddedSugars * factor, Oxalate = Oxalate * factor,
        Potassium = Potassium * factor, Phosphorus = Phosphorus * factor, Sources = Sources,
        Additional = Additional.Scale(factor)
    };

    public bool IsFinite => DiaryValues().All(IsFiniteAmount) && Additional.IsFinite;

    public static Nutrients Sum(IEnumerable<Nutrients> items)
    {
        var nutrition = items.ToArray();
        var rows = nutrition.Select(item => item.Values()).ToArray();
        return From(Enumerable.Range(0, 10).Select(i => SumKnown(rows.Select(row => row[i]))).ToArray()) with
        {
            AddedSugars = SumKnown(nutrition.Select(item => item.AddedSugars)),
            Oxalate = SumKnown(nutrition.Select(item => item.Oxalate)),
            Potassium = SumKnown(nutrition.Select(item => item.Potassium)),
            Phosphorus = SumKnown(nutrition.Select(item => item.Phosphorus)),
            Additional = new(SumKnown(nutrition.Select(item => item.Additional.TransFat)),
                SumKnown(nutrition.Select(item => item.Additional.VitaminD)),
                SumKnown(nutrition.Select(item => item.Additional.Iron)),
                SumKnown(nutrition.Select(item => item.Additional.Magnesium)),
                SumKnown(nutrition.Select(item => item.Additional.Zinc)),
                SumKnown(nutrition.Select(item => item.Additional.Selenium)))
            {
                VitaminC = SumKnown(nutrition.Select(item => item.Additional.VitaminC)),
                VitaminB12 = SumKnown(nutrition.Select(item => item.Additional.VitaminB12)),
                TotalFolate = SumKnown(nutrition.Select(item => item.Additional.TotalFolate)),
                Copper = SumKnown(nutrition.Select(item => item.Additional.Copper)),
                Manganese = SumKnown(nutrition.Select(item => item.Additional.Manganese))
            }
        };
    }

    private static bool IsFiniteAmount(double? value) => value is null || double.IsFinite(value.Value);

    private static double? SumKnown(IEnumerable<double?> values)
    {
        double sum = 0;
        foreach (var value in values)
        {
            if (value is not double amount) return null;
            sum += amount;
        }
        return sum;
    }
}
public record Food(long Id,string Name,string Kind,string Unit,double Reference,Nutrients Nutrition)
{
    internal const long UsdaIdBase = 10_000_000_000;
    internal const long CnfIdBase = 20_000_000_000;
    internal const long CofidIdBase = 70_000_000_000;
    internal const long CofidIdLimit = 80_000_000_000;
    internal const long AfcdIdBase = 80_000_000_000;
    internal const long AfcdIdLimit = 90_000_000_000;
    internal const string AfcdSource = "Australia AFCD";
    internal long? FdcId => Kind != "Custom" && Id > UsdaIdBase && Id < 2 * UsdaIdBase ? Id - UsdaIdBase : null;
    internal bool IsAfcd => Kind != "Custom" && Id is >= AfcdIdBase and < AfcdIdLimit;
    public string? Barcode {get;init;}
    public string? Published {get;init;}
    public string? Ingredients { get; init; }
    public string? MarketCountry { get; init; }
    public double? Calories => Nutrition.Calories;
    public string Source => (Kind, Id) switch
    {
        ("Custom", _) => "Custom food",
        (_, >= 1_000_000_000_000_000) => "Restaurant label",
        (_, >= 100_000_000_000_000) => "Open Food Facts (ODbL)",
        (_, >= AfcdIdBase and < AfcdIdLimit) => AfcdSource,
        (_, >= CofidIdBase and < CofidIdLimit) => "UK CoFID",
        (_, >= CnfIdBase) => "Health Canada CNF",
        (_, >= UsdaIdBase) => "USDA FoodData Central",
        _ => "Legacy 2007"
    };
    public string Basis => $"{Reference:0.##} {Unit}";
    internal string? MeasurementUnit => Unit.ToUpperInvariant() switch
    {
        "G" => "g",
        "ML" => "mL",
        _ => null
    };
}
public record Serving(string Label,double Amount);
public record DiaryEntry(long Id,string Date,string Meal,string Name,string Serving,double Quantity,Nutrients Nutrition)
{
    public long? FoodId {get;init;}
    public string? FoodKind {get;init;}
    public double? Calories=>Nutrition.Calories; public double? Carbs=>Nutrition.Carbs; public double? Fat=>Nutrition.Fat; public double? Protein=>Nutrition.Protein; public double? Fiber=>Nutrition.Fiber; public double? Sodium=>Nutrition.Sodium;
}
public record Exercise(long Id,string Name,double Minutes,double Calories)
{
    public string Method {get;init;}="unspecified";
    public double? Weight {get;init;}
    public double? Rate {get;init;}
    public double? Met {get;init;}
    public string SourceLabel => CalorieContext.Core.ActivityDiaryTransfer.EnergySource(Method);
    public double? LoggedCalories => Method == CalorieContext.Core.ActivityDiaryTransfer.UnavailableEnergy ? null : Calories;
    public double ActiveCredit => CalorieContext.Core.EnergyBalance.IsActive(Method)?Calories:0;

    internal static double? TotalLoggedCalories(IReadOnlyCollection<Exercise> exercises) => exercises.Count == 0 ? 0
        : exercises.Any(exercise => exercise.LoggedCalories.HasValue) ? exercises.Sum(exercise => exercise.LoggedCalories) : null;
}
public enum SymptomLevel { None, Mild, Moderate, Severe }

public record CheckIn(string Date, double? Weight, int? Steps, string Note)
{
    public SymptomLevel? Fatigue { get; init; }
    public SymptomLevel? JointSymptoms { get; init; }
}

public record CatalogNode(long NodeId,string Label,long? ItemId);
public record Activity(long Id,string Name,bool IsCustom,double? Rate);
