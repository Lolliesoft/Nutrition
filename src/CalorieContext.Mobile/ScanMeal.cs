using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal static class BarcodeLookup
{
    // UPC-A and its zero-prefixed EAN-13 are the same product. Never choose a
    // package based on the order in which the camera returned multiple labels.
    internal static (string? Code, string? Hint) SelectFrame(IEnumerable<string?> codes, string? previous)
    {
        string? match = null, seen = null;
        foreach (var code in codes)
        {
            if (GlobalTradeItemNumber.Normalize(code) is not { } id || seen == id) continue;
            if (seen != null) return (null, "More than one barcode. Move closer to one package.");
            seen = id;
            match = code;
        }
        return seen != null && seen == previous
            ? (null, "Already scanned. Choose Scan again to repeat.")
            : (match, null);
    }

    // Keep the original key so an existing choice to stay offline survives an upgrade.
    internal const string AutomaticKey = "automatic_barcode_online";
    internal const bool AutomaticDefault = true;

    // A failed catalog read isn't a confirmed miss. Manual search applies only to this code.
    internal static bool UseNetwork(bool explicitSearch, bool automatic, bool localMatch, bool catalogLoaded = true) =>
        explicitSearch || automatic && catalogLoaded && !localMatch;

    // The same package may have several editions. Pair only the exact offline
    // edition so a second request is never required to use a local match.
    internal static bool SameEdition(BrandedVersion version, UsdaBrandedResult hit) =>
        hit.FdcId == version.Product.Provenance.FdcId && hit.Barcode != null && hit.Barcode == version.Product.Barcode;

    internal static BrandedVersion[] OtherLabels(BrandedVersion[] offline, IReadOnlyList<SavedProduct> saved,
        IEnumerable<UsdaBrandedResult> online) =>
        offline.Where(v => !saved.Any(s => s.Favorite == v.Product.Favorite)
            && !online.Any(hit => SameEdition(v, hit))).ToArray();
}

internal sealed record ScanPortion
{
    // Product nutrition is per serving. Other foods are already scaled to the chosen portion.
    internal ScanPortion(SavedProduct product, double amount, PortionUnit unit) =>
        (Product, Amount, Unit) = (product, amount, unit);
    internal ScanPortion(RecipeIngredient food) => (Food, Amount, Unit) = (food, food.Amount, food.Unit);
    internal SavedProduct? Product { get; }
    internal RecipeIngredient? Food { get; }
    internal double Amount { get; init; }
    internal PortionUnit Unit { get; }
    internal string? Barcode => Product?.Barcode ?? Food?.Nutrition.Details.ProductSource?.Barcode;

    internal DiaryEntry Entry(DateOnly day, string meal)
    {
        if (Product != null) return Product.ForDiary(day, meal, Amount, Unit);
        var food = Food!;
        return new(0, day, meal, food.Name, food.UsesGrams ? food.Amount : null, food.FoodId, food.Nutrition)
        {
            Serving = food.Serving, Quantity = food.UsesGrams ? null : food.Amount
        };
    }

    // A legacy quick entry may only describe one logged portion, with no weight.
    internal static RecipeIngredient Ingredient(DiaryEntry entry) =>
        new(entry.Name, entry.Grams ?? entry.Quantity ?? 1,
            entry.Grams.HasValue ? entry.Serving : entry.Serving ?? "logged portion", entry.FoodId, entry.Nutrition)
        { Unit = entry.Grams.HasValue ? PortionUnit.Grams : PortionUnit.Servings };

    internal ScanPortion? IncreaseServing(SavedProduct product)
    {
        if (Product != product) return null;
        var increment = Unit == PortionUnit.Grams ? product.Nutrition.Details.ServingMeasurements?.Weight : 1d;
        if (increment is not > 0 || ServingMeasurements.PositiveAmount(Amount + increment.Value) is not double total
            || total <= Amount) return null;
        return this with { Amount = total };
    }

    public string Name => Product?.Name ?? Food!.Name;
    public string Detail
    {
        get
        {
            var item = Entry(default, "");
            return $"{item.PortionDescription} · {item.SourceName ?? "Manual"}";
        }
    }
    public string Energy => Entry(default, "").Energy;
}

internal sealed class ScanMeal(DateOnly day, string? meal, EntryDestination destination)
{
    internal DateOnly Day { get; set; } = day;
    internal MealEdit? Editing { get; set; }
    internal string Meal { get; set; } = meal ?? DiaryEntry.Meals[0];
    internal EntryDestination Destination { get; } = destination;
    internal string? Token { get; set; }
    internal List<ScanPortion> Items { get; } = [];
    internal bool Contains(SavedProduct product) => product.Barcode != null && Items.Any(item => item.Barcode == product.Barcode);
    internal DiaryEntry[] Entries(ScanPortion? except = null) => Items.Where(item => !ReferenceEquals(item, except))
        .Select(p => p.Entry(Day, Meal)).ToArray();
}

internal sealed record ScanReview(DiaryEntry[] Entries, IReadOnlyList<DiaryEntry> Existing,
    EntryDestination Destination, PlanReview Checks)
{
    internal int Generation { get; init; }
    internal DateOnly Day => Entries[0].Day;
    internal string? ScanToken { get; init; }
    internal EntryDestination Origin { get; init; } = Destination;
    internal RecipeIngredient[] Ingredients => Entries.Select(ScanPortion.Ingredient).ToArray();
    internal IReadOnlyList<DiaryNutrient> Tracked { get; init; } = [];
    internal DiaryTargets Targets { get; init; }
    internal HealthAdvisorSettings Advisor { get; init; }
    internal MealImpact Impact => MealImpact.Create(Existing, Entries, Targets, Tracked, Advisor, Checks, Destination == EntryDestination.Draft);
    internal string Nutrients => string.Join("  ·  ", DiaryNutrientTotal.ForFoods(Entries, Tracked)
        .Select(t => $"{t.Name} {(t.Logged.IsComplete ? t.Amount : "—")}"));
    internal string Macros => $"Protein {Nutrition.FormatGrams(Total.Protein)}  ·  Carbs {Nutrition.FormatGrams(Total.Carbs)}  ·  Fat {Nutrition.FormatGrams(Total.Fat)}";
    internal string Meal => Entries[0].Meal;
    internal Nutrition Total => Nutrition.Total(Entries);
    internal string ProjectedEnergy => Nutrition.FormatCalories(Nutrition.Total([.. Existing, .. Entries]).Calories);
}

internal sealed partial class DiaryStore
{
    internal ScanReview ReviewScans(DiaryEntry[] entries, EntryDestination destination)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        // A restored backup can contain identical day rows and pending scan
        // tokens. Require a fresh review before writing to a different diary.
        int generation = EntryGeneration;
        return ReviewScans(db, tx, entries, destination) with { Generation = generation };
    }

    private static ScanReview ReviewScans(SqliteConnection db, SqliteTransaction tx, DiaryEntry[] entries,
        EntryDestination destination)
    {
        if (entries.Length == 0 || string.IsNullOrWhiteSpace(entries[0].Meal)
            || destination is not (EntryDestination.Diary or EntryDestination.Draft)
            || entries.Any(item => item.Id != 0 || item.HasLeftover || item.Day != entries[0].Day || item.Meal != entries[0].Meal
                || string.IsNullOrWhiteSpace(item.Name) || !item.HasPortion
                || ServingMeasurements.PositiveAmount(item.Grams ?? item.Quantity!.Value) == null))
            throw new InvalidDataException("Review your scanned foods and meal.");

        var day = entries[0].Day;
        var plan = ReadMealPlan(db, tx, day);
        var existing = destination == EntryDestination.Draft ? plan.ProjectedEntries() : plan.Logged;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var marked = ReadProblemFoods(command).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var advisor = ReadHealthAdvisorSettings(db, tx);
        var review = PlanReview.Create(new(entries, existing, plan.Targets), advisor, marked);
        return new(entries, existing, destination, review) { Tracked = ReadDiaryNutrients(db, tx), Targets = plan.Targets, Advisor = advisor };
    }

    internal bool TrySaveScans(ScanReview reviewed) => TrySaveScans(reviewed, out _);

    internal bool TrySaveScans(ScanReview reviewed, out ScanUndo? undo)
    {
        undo = null;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (!FinishScanList(cmd, reviewed)) return false;
        var fresh = ReviewScans(db, tx, reviewed.Entries, reviewed.Destination);
        if (fresh.Targets != reviewed.Targets || !fresh.Existing.SequenceEqual(reviewed.Existing)
            || !fresh.Checks.Alerts.SequenceEqual(reviewed.Checks.Alerts)
            || !fresh.Checks.Details.SequenceEqual(reviewed.Checks.Details))
            return false;
        BeginScanUndo(cmd, reviewed.Destination);
        var token = Guid.NewGuid().ToString("N");
        foreach (var item in fresh.Entries)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = InsertEntry(fresh.Destination).TrimEnd(';') + " RETURNING id;";
            BindDatedFood(cmd, item);
            if (cmd.ExecuteScalar() is not long id)
                throw new InvalidDataException("The scanned food could not be saved.");
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO scan_undo (destination,entry_id,token) VALUES ($dest,$id,$token);";
            cmd.Parameters.AddWithValue("$dest", (int)fresh.Destination);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$token", token);
            cmd.ExecuteNonQuery();
            RememberScan(cmd, item);
        }
        CommitFoodLog(tx, fresh.Day, fresh.Destination == EntryDestination.Diary ? fresh.Entries.Length : 0);
        undo = new(token, fresh.Destination, fresh.Day, fresh.Meal, fresh.Entries.Length);
        return true;
    }
}
