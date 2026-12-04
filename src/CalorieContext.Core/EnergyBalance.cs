namespace CalorieContext.Core;

public static class EnergyBalance
{
    public static double? Known(double? value) => value is double v && double.IsFinite(v) ? v : null;
    public static double Adjustment(double? percent) => Math.Clamp(Known(percent) ?? 0, 0, 100);
    public static double? Budget(double? target, double active, double percent) => target is double t && double.IsFinite(t) && t > 0 ? Known(t + active * Adjustment(percent) / 100) : null;
    public static double? Net(double? food, double logged) => Known(food - logged);
    public static bool IsActive(string method) => method is "manual-active" or "device-active" or "met" or "custom-active";
    public static double? Estimate(double met, double pounds, double minutes)
    {
        if (!double.IsFinite(met) || met < 1 || !double.IsFinite(pounds) || pounds <= 0 || !double.IsFinite(minutes) || minutes <= 0) return null;
        // Standard adult MET oxygen cost: 3.5 mL/kg/min, approximately 5 kcal/L oxygen.
        // Subtract one resting MET to estimate active, not gross, exercise energy.
        return Known((met - 1) * 3.5 * (pounds * 0.45359237) / 200 * minutes);
    }
}
public sealed record ActivityMet(double Value, string Code, string Assumption, string Source);
public static class ExerciseMetCatalog
{
    // Exact legacy names only; do not infer an intensity for unmatched activities.
    static readonly Dictionary<string,ActivityMet> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Walking, 2.0mph, slow pace"] = new(2.8,"17152","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Outdoor, 2.0 mph, slow pace"] = new(2.8,"17152","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Outdoor, 2.5 mph"] = new(3.0,"17170","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Outdoor, 3.0 mph, moderate pace"] = new(3.8,"17190","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Outdoor, 3.5 mph, brisk pace, walking for exercise"] = new(4.8,"17200","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Outdoor, 4.0 mph, very, very brisk pace"] = new(5.5,"17220","Level firm surface","https://pacompendium.com/walking/"),
        ["Walking: Treadmill, 2.0 mph, slow pace"] = new(3.0,"17349","0% incline","https://pacompendium.com/walking/"),
        ["Walking: Treadmill, 3.0 mph, moderate pace"] = new(3.8,"17355","0% incline","https://pacompendium.com/walking/"),
        ["Walking: Treadmill, 4.0 mph, very brisk pace"] = new(5.8,"17361","0% incline","https://pacompendium.com/walking/"),
        ["Cycling, Outdoor, < 10mph, leisurely pace"] = new(4.0,"01010","Leisure pace","https://pacompendium.com/bicycling/"),
        ["Cycling: Outdoor, < 10mph, leisurely pace"] = new(4.0,"01010","Leisure pace","https://pacompendium.com/bicycling/"),
        ["Cycling: Stationary, light effort, 50 watts (< 10 mph)"] = new(4.0,"01214","50 watts","https://pacompendium.com/bicycling/"),
        ["Pilates, General"] = new(2.8,"02105","General Pilates","https://pacompendium.com/conditioning-exercise/"),
        ["Pilates: General"] = new(2.8,"02105","General Pilates","https://pacompendium.com/conditioning-exercise/"),
        ["Yoga: Hatha"] = new(2.3,"02150","Standard Hatha","https://pacompendium.com/conditioning-exercise/")
    };
    public static ActivityMet? Find(string name) => Map.GetValueOrDefault(name);
}
