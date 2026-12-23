namespace CalorieContext.Mobile;

internal enum ActivityArt { SportsKit, Shoe, Hockey, Dumbbell, Bicycle }

internal static class ActivityIllustration
{
    // Use whole names, not search keywords or broad workout groups. Field hockey,
    // water walking and an arm bike need the general artwork.
    private static readonly Dictionary<string, ActivityArt> ByName = Build();

    internal static ActivityArt For(string? name) =>
        name != null && ByName.TryGetValue(name.Trim(), out var art) ? art : ActivityArt.SportsKit;

    private static Dictionary<string, ActivityArt> Build()
    {
        var names = new Dictionary<string, ActivityArt>(StringComparer.OrdinalIgnoreCase);
        void Add(ActivityArt art, params string[] sports)
        {
            foreach (var sport in sports) names.Add(sport, art);
        }

        Add(ActivityArt.Shoe, "Walking", "Running", "Jogging", "Treadmill walking", "Treadmill running",
            "Hill walking", "Dog walking", "Stroller walking", "Nordic walking", "Track running",
            "Cross-country running", "Stroller running", "Walk", "Run", "Jog", "Treadmill run",
            "Treadmill walk", "Trail running", "Trail run", "Indoor walk", "Outdoor walk",
            "Indoor run", "Outdoor run");
        Add(ActivityArt.Hockey, "Ice hockey", "Hockey", "Ice-hockey", "Shinny");
        Add(ActivityArt.Dumbbell, "Strength", "Squats & deadlifts", "Kettlebell swings",
            "Strength training", "Weight training", "Resistance training", "Weightlifting",
            "Weight lifting", "Weights", "Lifting weights", "Dumbbells");
        Add(ActivityArt.Bicycle, "Cycling", "Mountain biking", "BMX", "E-bike", "Stationary cycling",
            "Spin class", "Virtual cycling", "Cycle", "Bike", "Biking", "Bicycling", "Bike ride",
            "Stationary bike", "Exercise bike", "Indoor cycling", "Road cycling", "Spinning");

        // Accept a saved preset with its full pace, but never drop arbitrary text
        // after a separator in a custom activity.
        foreach (var pace in ActivityCalories.Paces)
            if (names.TryGetValue(pace.Sport, out var art)) names.Add(pace.Name, art);
        return names;
    }
}
