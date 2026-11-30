namespace NutritionDiary.Wpf;
public record Nutrients(double? Calories, double? Carbs, double? Fat, double? Protein, double? Fiber, double? SatFat, double? Cholesterol, double? Sodium, double? Sugar, double? Calcium)
{
    public double?[] Values() => [Calories, Carbs, Fat, Protein, Fiber, SatFat, Cholesterol, Sodium, Sugar, Calcium];
    public static Nutrients From(double?[] a) => new(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8],a[9]);
    public Nutrients Scale(double factor) => From(Values().Select(x=>x*factor).ToArray());
    public static Nutrients Sum(IEnumerable<Nutrients> items) { var rows=items.Select(x=>x.Values()).ToArray(); return From(Enumerable.Range(0,10).Select(i=>rows.Any(r=>r[i] is null)?(double?)null:rows.Sum(r=>r[i]??0)).ToArray()); }
}
public record Food(long Id,string Name,string Kind,string Unit,double Reference,Nutrients Nutrition)
{
    public string? Barcode {get;init;}
    public string? Published {get;init;}
    public double? Calories => Nutrition.Calories;
    public string Source => Kind=="Custom"?"Custom food":Id>=1000000000000000?"Restaurant label":Id>=100000000000000?"Open Food Facts (ODbL)":Id>=20000000000?"Health Canada CNF":Id>=10000000000?"USDA FoodData Central":"Legacy 2007";
    public string Basis => $"{Reference:0.##} {Unit}";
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
    public string SourceLabel => Method switch { "met"=>"MET estimate", "custom-active"=>"Custom estimate", "device-active"=>"Device active", "manual-active"=>"Manual active", _=>"Total / unknown" };
    public double ActiveCredit => CalorieSoft.Core.EnergyBalance.IsActive(Method)?Calories:0;
}
public record CheckIn(string Date,double? Weight,int? Steps,string Note);

public record CatalogNode(long NodeId,string Label,long? ItemId);
public record Activity(long Id,string Name,bool IsCustom,double? Rate);
