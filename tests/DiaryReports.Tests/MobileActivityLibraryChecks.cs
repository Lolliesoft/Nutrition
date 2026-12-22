using CalorieContext.Mobile;
using CalorieContext.Core;

internal static class MobileActivityLibraryChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Activity library · " + reason);
        }

        var library = new ActivityLibrary([], [], []);
        var all = library.Search(ActivityShelf.All, "");
        Check(all.Length >= 100 && all.Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == all.Length,
            "Count different sports, not intensities.");
        Check(ActivityLibrary.Categories.SelectMany(c => library.Search(ActivityShelf.All, null, c)).Count() == all.Length,
            "Every sport has exactly one category.");
        Check(ActivityCalories.Paces.DistinctBy(p => p.Code).Count() == ActivityCalories.Paces.Length &&
              ActivityCalories.Paces.All(p => p.Reference.StartsWith("https://pacompendium.com/") && p.Reference.EndsWith('/')),
            "Unique Compendium presets and source links.");
        Check(ActivityLibrary.DefaultWalk is { Code: "17190", Met: 3.8 }, "Keep the existing default.");
        Check(library.Search(ActivityShelf.All, "bIkE").Any(a => a.Name == "Cycling") &&
              library.Search(ActivityShelf.All, "cross trainer").Any(a => a.Name == "Elliptical"), "Search aliases.");
        Check(library.Search(ActivityShelf.All, "hockey", "Winter sports").Select(x => x.Name).SequenceEqual(["Ice hockey"]),
            "Separate field and ice hockey.");
        var hockey = library.Search(ActivityShelf.All, "  compétitive   HOCKEY ").Single();
        Check(hockey.Pace?.Code == "15362", "Intensity, accent, whitespace, case and token order.");
        Check(library.Search(ActivityShelf.All, "swimming butterfly").Single(r => r.Name == "Swimming").Pace!.Pace.Contains("Butterfly") &&
              library.Search(ActivityShelf.All, "cycling stationary").Single(r => r.Name == "Cycling").Pace?.Code == "01214",
            "Named intensity takes priority over broad synonyms.");
        Check(library.Search(ActivityShelf.All, "running 5.5 mph").First().Pace?.Code == "12045" &&
              library.Search(ActivityShelf.All, "running 5,5 mph").First().Pace?.Code == "12045" &&
              library.Search(ActivityShelf.All, "treadmill walking 4 mph").First().Pace?.Code == "17361",
            "Decimal speeds and exact numeric terms.");
        Check(library.Search(ActivityShelf.All, "walking slow brisk").Length == 0, "Words must describe the same pace.");
        Check(library.Search(ActivityShelf.Recent, null).Length == 0 && library.Search(ActivityShelf.Favorites, "").Length == 0 &&
              library.Search(ActivityShelf.All, "pickleball").Length == 0, "No invented history, stars or estimates.");

        var day = new DateOnly(2026, 12, 22);
        var walk = ActivityLibrary.DefaultWalk;
        ActivityCheckIn Estimated(ActivityPace p) => new(1, day, p.Name, 40) { Energy = new(120, "met", Weight: 170, Met: p.Met) };
        library = new ActivityLibrary([
            new(4, day, "Park laps", 10) { Energy = new(24, "device-active") },
            Estimated(hockey.Pace!), Estimated(ActivityCalories.Paces.First(p => p.Sport == "Ice hockey")),
            Estimated(walk), new(3, day, "Running", 20) { Energy = new(50, "manual-total") }
        ], ["ice hockey"], ["Park laps", "Running"]);
        var recent = library.Search(ActivityShelf.Recent, "");
        Check(recent.Select(r => r.Name).SequenceEqual(["Park laps", "Ice hockey", "Walking", "Running"]) &&
              recent[0].Pace == null && recent[3].Pace == null, "Newest sport once. No guessed MET for watch or manual.");
        Check(library.Search(ActivityShelf.Favorites, "ice").Single().Pace == hockey.Pace &&
              library.Search(ActivityShelf.All, "general play hockey").Single().Pace?.Code == "15360",
            "A favorite recalls the previous pace unless the search requests another.");
        Check(library.Search(ActivityShelf.Favorites, "park").Single().Pace == null, "A custom favorite is manual.");
        var elliptical = library.Search(ActivityShelf.All, "elliptical").First().Pace!;
        Check(WorkoutHistory.SameSport(Estimated(elliptical), "Elliptical") &&
              !WorkoutHistory.SameSport(new(0, day, "Elliptical · Other", 40), "Elliptical") &&
              !WorkoutHistory.SameSport(new(0, day, "Water walking", 20), "Walking"),
            "Match watch sports to known estimates, without stripping arbitrary names.");
        Check(library.Search(ActivityShelf.Favorites, "running").Single().Pace == null &&
              !library.Search(ActivityShelf.All, "running").First().Favorite, "Keep a manual favorite separate from the sport.");
        library.SetFavorite("Running", false, true);
        library.SetFavorite("ICE HOCKEY", false, false);
        library.SetFavorite("Walking", true, false);
        Check(!library.Search(ActivityShelf.Recent, "hockey").Single().Favorite &&
              library.Search(ActivityShelf.Favorites, null).Select(x => x.Name).SequenceEqual(["Park laps", "Walking"]),
            "All shelves reflect added and removed favorites.");
        Console.WriteLine($"Android activity library with {all.Length} sports, {ActivityCalories.Paces.Length} intensities, search, favorites and reuse passed.");
    }
}
