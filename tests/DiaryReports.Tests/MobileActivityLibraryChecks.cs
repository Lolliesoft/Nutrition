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
        Check(ActivityIllustration.For(ActivityLibrary.DefaultWalk.Sport) == ActivityArt.Shoe &&
              ActivityIllustration.For("Treadmill run") == ActivityArt.Shoe &&
              ActivityIllustration.For("  ICE HOCKEY  ") == ActivityArt.Hockey &&
              ActivityIllustration.For("Strength training") == ActivityArt.Dumbbell &&
              ActivityIllustration.For("Weightlifting") == ActivityArt.Dumbbell &&
              ActivityIllustration.For("Weight training") == ActivityArt.Dumbbell &&
              ActivityIllustration.For("Stationary cycling") == ActivityArt.Bicycle &&
              ActivityIllustration.For("Bike ride") == ActivityArt.Bicycle,
            "Manual, Health Connect and default activity names select the matching illustration.");
        foreach (var pace in ActivityCalories.Paces)
        {
            var expected = pace.Sport switch
            {
                "Ice hockey" => ActivityArt.Hockey,
                "Strength" or "Kettlebell swings" or "Squats & deadlifts" => ActivityArt.Dumbbell,
                "Hiking" or "Backpacking" or "Stair climbing" or "Unicycling" => ActivityArt.SportsKit,
                _ when pace.Category == "Walking & running" => ActivityArt.Shoe,
                _ when pace.Category == "Cycling" => ActivityArt.Bicycle,
                _ => ActivityArt.SportsKit
            };
            Check(ActivityIllustration.For(pace.Sport) == expected && ActivityIllustration.For(pace.Name) == expected,
                $"Artwork stays the same when selecting or reopening {pace.Name}.");
        }
        Check(new string?[] { null, "   ", "Roller hockey", "Field hockey", "Water walking", "Arm bike",
                "Running errands", "Ice hockey · Coach", "Yoga", "My custom activity" }
            .All(name => ActivityIllustration.For(name) == ActivityArt.SportsKit),
            "Use the sports kit for unknown activities and similar names for other sports.");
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
        Check(library.Shortcuts().Length == 0 && library.Search(ActivityShelf.Recent, null).Length == 0 &&
              library.Search(ActivityShelf.Favorites, "").Length == 0 &&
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

        var shortcuts = library.Shortcuts();
        Check(shortcuts.Length == 4 && shortcuts[0] is { Name: "Park laps", Favorite: true, Minutes: 10, Pace: null } &&
              shortcuts[0].ShortcutDetail.Contains("Duration only") && !shortcuts[0].ShortcutDescription.Contains("24") &&
              shortcuts[1] is { Name: "Walking", Favorite: true, Minutes: 40 } && shortcuts[1].Pace == walk &&
              shortcuts[2].Pace == hockey.Pace && !shortcuts[2].Favorite && shortcuts[3].Minutes == 20,
            "Show the newest activity and a distinct favorite first, deduplicate stars, and never copy device energy.");
        var overlap = new ActivityLibrary([
            new(4, day, "walking", 12) { Energy = new(150, "manual-total") },
            Estimated(walk) with { Minutes = 42.5 },
            Estimated(ActivityCalories.Paces.First(p => p.Sport == "Walking")) with { Minutes = 20 },
            new(2, day, "Legacy", 1441)
        ], ["WALKING", "Cycling"], ["Walking"]);
        var saved = overlap.Search(ActivityShelf.Favorites, "walking");
        Check(saved.Single(r => r.Pace != null) is { Pace.Code: "17190", Minutes: 42.5 } &&
              saved.Single(r => r.Pace == null).Minutes == 12 &&
              overlap.Shortcuts().Count(r => r.Name.Equals("walking", StringComparison.OrdinalIgnoreCase)) == 2,
            "Match the latest duration to the exact intensity, and keep same-named manual choices separate.");
        Check(overlap.Search(ActivityShelf.All, "walking").First().Minutes == null &&
              overlap.Search(ActivityShelf.Favorites, "walking brisk").Single().Minutes == null &&
              overlap.Shortcuts().Single(r => r.Name == "Cycling").Minutes == null &&
              overlap.Shortcuts().Single(r => r.Name == "Legacy").Minutes == null,
            "Skip duration prefill for All, a different intensity, an unused favorite or a non-repeatable duration.");
        var busy = new ActivityLibrary(Enumerable.Range(0, 30).Select(i => new ActivityCheckIn(i, day, $"Laps {i}", i + 1)),
            ["Yoga", "Elliptical", "Cycling"], []);
        Check(busy.Shortcuts().Select(r => r.Name).SequenceEqual(["Laps 0", "Cycling", "Laps 1", "Elliptical", "Laps 2", "Yoga"]),
            "Limit the strip to six, leaving space for both groups.");
        var selected = overlap.Shortcuts().Single(r => r.Pace == walk);
        var checkInWeight = new WeightCheckIn(day, 80, WeightUnit.Kilograms);
        Check(ActivityCalories.Estimate(selected.Pace!.Met, checkInWeight, selected.Minutes!.Value) is { Calories: 166.6 },
            "A repeat with a new weight produces a fresh estimate rather than the old 120 kcal.");
        Console.WriteLine($"Android activity library with {all.Length} sports, {ActivityCalories.Paces.Length} intensities, search, favorites and reuse passed.");
    }
}
