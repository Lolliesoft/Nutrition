using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal static class BarcodeLookup
{
    // A manual online lookup applies to this barcode only.
    internal static bool UseNetwork(bool explicitSearch, bool automatic, bool localMatch) =>
        explicitSearch || automatic && !localMatch;

    internal static BrandedVersion[] OtherLabels(BrandedVersion[] offline, IReadOnlyList<SavedProduct> saved,
        IEnumerable<UsdaBrandedResult> online) =>
        offline.Where(v => !saved.Any(s => s.Favorite == v.Product.Favorite)
            && !online.Any(hit => hit.FdcId == v.Product.Provenance.FdcId)).ToArray();
}

internal sealed record ScanPortion(SavedProduct Product, double Amount, PortionUnit Unit)
{
    internal DiaryEntry Entry(DateOnly day, string meal) => Product.ForDiary(day, meal, Amount, Unit);
    public string Name => Product.Name;
    public string Detail => $"{Entry(default, "").PortionDescription} · {Product.SourceName}";
    public string Energy => Entry(default, "").Energy;
}

internal sealed class ScanMeal(DateOnly day, string? meal, EntryDestination destination)
{
    internal DateOnly Day { get; } = day;
    internal string Meal { get; set; } = meal ?? DiaryEntry.Meals[0];
    internal EntryDestination Destination { get; } = destination;
    internal List<ScanPortion> Items { get; } = [];
    internal bool Contains(SavedProduct product) => Items.Any(item => item.Product.Barcode == product.Barcode);
    internal DiaryEntry[] Entries(ScanPortion? except = null) => Items.Where(item => !ReferenceEquals(item, except))
        .Select(p => p.Entry(Day, Meal)).ToArray();
}

internal sealed record ScanReview(DiaryEntry[] Entries, IReadOnlyList<DiaryEntry> Existing,
    EntryDestination Destination, PlanReview Checks)
{
    internal DateOnly Day => Entries[0].Day;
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
        return ReviewScans(db, tx, entries, destination);
    }

    private static ScanReview ReviewScans(SqliteConnection db, SqliteTransaction tx, DiaryEntry[] entries,
        EntryDestination destination)
    {
        if (entries.Length == 0 || string.IsNullOrWhiteSpace(entries[0].Meal)
            || destination is not (EntryDestination.Diary or EntryDestination.Draft)
            || entries.Any(item => item.Id != 0 || item.HasLeftover || item.Day != entries[0].Day || item.Meal != entries[0].Meal
                || item.Nutrition.Details.ProductSource?.Barcode is null || !item.HasPortion))
            throw new InvalidDataException("Review your scanned foods and meal.");

        var day = entries[0].Day;
        var plan = ReadMealPlan(db, tx, day);
        var existing = destination == EntryDestination.Draft ? plan.ProjectedEntries() : plan.Logged;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var marked = ReadProblemFoods(command).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var review = PlanReview.Create(new(entries, existing, plan.Targets), ReadHealthAdvisorSettings(db, tx), marked);
        return new(entries, existing, destination, review);
    }

    internal bool TrySaveScans(ScanReview reviewed)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var fresh = ReviewScans(db, tx, reviewed.Entries, reviewed.Destination);
        if (!fresh.Existing.SequenceEqual(reviewed.Existing)
            || !fresh.Checks.Alerts.SequenceEqual(reviewed.Checks.Alerts)
            || !fresh.Checks.Details.SequenceEqual(reviewed.Checks.Details))
            return false;
        foreach (var item in fresh.Entries) Save(db, tx, item, reviewed.Destination);
        tx.Commit();
        return true;
    }
}
