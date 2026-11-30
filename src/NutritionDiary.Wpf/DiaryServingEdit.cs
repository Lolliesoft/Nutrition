namespace NutritionDiary.Wpf;

// Edit the recorded nutrition snapshot rather than silently replacing it with a newer label.
public sealed class DiaryServingEdit
{
    public DiaryEntry Original { get; }
    public IReadOnlyList<Serving> Options { get; }
    public Serving Initial { get; }
    public Food? VerifiedFood { get; }
    public bool Verified => VerifiedFood is not null;
    DiaryServingEdit(DiaryEntry row,IReadOnlyList<Serving> options,Serving initial,Food? food)
    { Original=row;Options=options;Initial=initial;VerifiedFood=food; }
    static bool Positive(double value)=>double.IsFinite(value)&&value>0;
    static bool SameNutrition(Nutrients a,Nutrients b)=>a.Values().Zip(b.Values()).All(v=>
        v.First.HasValue==v.Second.HasValue&&(!v.First.HasValue||
        Math.Abs(v.First.Value-v.Second!.Value)<=1e-6*Math.Max(1,Math.Abs(v.First.Value))));
    public static DiaryServingEdit Create(DiaryEntry row,Food? food,IEnumerable<Serving> servings)
    {
        if(!Positive(row.Quantity))throw new ArgumentException("The original diary quantity is invalid.");
        // Do not guess conversions for a missing product, changed formulation or ambiguous serving label.
        if(food is not null&&Positive(food.Reference)){
            var options=servings.Where(s=>Positive(s.Amount)&&!string.IsNullOrWhiteSpace(s.Label))
                .Distinct().GroupBy(s=>s.Label,StringComparer.Ordinal).Where(g=>g.Count()==1)
                .Select(g=>g.Single()).ToArray();
            var original=options.SingleOrDefault(s=>s.Label==row.Serving);
            if(original is not null&&SameNutrition(row.Nutrition,food.Nutrition.Scale(row.Quantity*original.Amount/food.Reference)))
                return new(row,options,original,food);
        }
        var fallback=new Serving(row.Serving,1);
        return new(row,new[]{fallback},fallback,null);
    }
    public Nutrients Calculate(Serving serving,double quantity)
    {
        if(!Options.Contains(serving)||!Positive(quantity))throw new ArgumentException("Choose a serving and enter a positive quantity.");
        double factor=(quantity/Original.Quantity)*(serving.Amount/Initial.Amount);
        if(!Positive(factor))throw new ArgumentException("The serving quantity is outside the supported range.");
        var n=Original.Nutrition.Scale(factor);
        if(n.Values().Any(v=>v.HasValue&&!double.IsFinite(v.Value)))throw new ArgumentException("The serving quantity is too large.");
        return n;
    }
}
