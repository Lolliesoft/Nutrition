namespace CalorieSoft.Core;

public enum StoneType { Unknown, CalciumOxalate, UricAcid, CalciumPhosphate, Other }
public sealed record HealthProfile(bool Liver=false, bool Stones=false, bool Digestive=false, StoneType Stone=StoneType.Unknown, double? SodiumBudget=null, double? SaturatedFatBudget=null, double? CalciumTarget=null)
{
    public bool Enabled => Liver || Stones || Digestive;
}
public sealed record HealthNutrition(double? Calories, double? SaturatedFat, double? Sodium, double? Sugar, double? Calcium, double? Fiber, double? Fat, double? Protein);
public sealed record HealthNote(string Topic,string Level,string Message);
public static class HealthAdvisor
{
    public const string LiverSource="https://www.niddk.nih.gov/health-information/liver-disease/nafld-nash/eating-diet-nutrition";
    public const string StoneSource="https://www.niddk.nih.gov/health-information/urologic-diseases/kidney-stones/eating-diet-nutrition";
    public const string Disclaimer="Educational guidance only; not a diagnosis, treatment plan or food safety rating. Follow your clinician's advice. Food values may be outdated or incomplete.";
    static string Amount(double? v,string unit)=>v is double d && double.IsFinite(d) && d>=0?$"{d:0.##} {unit}":"unknown";
    static HealthNote Budget(string topic,string label,double? value,double? target,string unit,bool daily)
    {
        string amount=Amount(value,unit);
        if(value is not double v || !double.IsFinite(v) || v<0)return new(topic,"Unknown",$"{label}: unknown; cannot assess this {(daily?"day":"serving") } against a target.");
        if(target is not double t||!double.IsFinite(t)||t<=0)return new(topic,"Information",$"{label}: {amount}. No personal daily budget configured.");
        return new(topic,v>t?"Over budget":!daily&&v/t>=0.2?"Review portion":"Information",$"{label}: {amount} ({v/t:P0} of your configured daily budget of {t:0.##} {unit}).");
    }
    public static IReadOnlyList<HealthNote> Evaluate(HealthProfile p,HealthNutrition n,bool daily=false,string? foodName=null)
    {
        var notes=new List<HealthNote>();
        if(p.Liver){
            if(daily)notes.Add(new("Fatty liver","Food choices","Choose vegetables, fruit, whole grains, legumes and unsaturated fats as tolerated; replace sugary drinks with unsweetened drinks and limit saturated fats."));
            notes.Add(Budget("Fatty liver","Saturated fat",n.SaturatedFat,p.SaturatedFatBudget,"g",daily));
            notes.Add(new("Fatty liver","Information",$"Total sugar: {Amount(n.Sugar,"g")}. Added sugar is not measured; check the label. Prefer unsweetened drinks and foods with unsaturated fats over saturated fats."));
            notes.Add(new("Fatty liver","Information",$"Fibre: {Amount(n.Fiber,"g")}. Choose fibre-rich foods as tolerated; gradual changes are preferable during digestive symptoms."));
        }
        if(p.Stones){
            notes.Add(Budget("Kidney stones","Sodium",n.Sodium,p.SodiumBudget,"mg",daily));
            string calcium=$"Dietary calcium: {Amount(n.Calcium,"mg")}. Do not automatically restrict dietary calcium.";
            if(p.CalciumTarget is double c&&double.IsFinite(c)&&c>0&&n.Calcium is double a&&double.IsFinite(a)&&a>=0)calcium+=$" ({a/c:P0} of your personal daily target of {c:0.##} mg.)";
            notes.Add(new("Kidney stones","Information",calcium));
            string guidance=p.Stone switch {
                StoneType.Unknown=>"Stone type unknown. No oxalate or purine restriction is inferred; discuss stone analysis and urine testing with your clinician.",
                StoneType.CalciumOxalate=>"Oxalate is not in this catalog. Review foods such as spinach and almonds with your clinician; adequate dietary calcium is important.",
                StoneType.UricAcid=>"Purines are not in this catalog. Discuss animal-protein portions and urine chemistry with your clinician.",
                _=>"Follow stone-specific advice from your clinician; this catalog cannot assess stone-specific risk."};
            notes.Add(new("Kidney stones","Conditional",guidance));
            if(!daily && p.Stone==StoneType.CalciumOxalate && foodName is not null && System.Text.RegularExpressions.Regex.IsMatch(foodName,@"\b(spinach|almonds?)\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                notes.Add(new("Kidney stones","Review ingredients","Food name mentions spinach or almonds, which can be high in oxalate. Check the actual ingredients and your clinician's advice; oxalate content is not quantified."));
            notes.Add(new("Kidney stones","Caution","Follow your clinician's fluid instructions, particularly during an active stone or possible obstruction. Dietary guidance does not treat a blockage."));
        }
        if(p.Digestive)notes.Add(new("Digestive tolerance","Conditional",$"Fat: {Amount(n.Fat,"g")}; fibre: {Amount(n.Fiber,"g")}. Adjust portions to your tolerance and record symptoms; this is not a prediction of symptoms."));
        return notes;
    }
    public static string Format(IEnumerable<HealthNote> notes)=>string.Join("\n\n",notes.Select(n=>$"{n.Topic} · {n.Level}\n{n.Message}"));
}
