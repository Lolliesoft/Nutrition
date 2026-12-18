using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record PersonalPortion(string Label, string? Serving, double Amount, PortionUnit Unit)
{
    internal bool IsValid => Label is { Length: > 0 and <= 48 } && !string.IsNullOrWhiteSpace(Label)
        && Enum.IsDefined(Unit) && ServingMeasurements.PositiveAmount(Amount).HasValue
        && (Serving != null || Unit == PortionUnit.Grams);

    // An edited label can use a completely different serving. Never infer a conversion.
    internal RecipeIngredient? Apply(RecipeIngredient food) =>
        IsValid && food.Serving == Serving ? food.ForPortion(Amount, Unit) : null;
}

internal sealed record FoodPreference
{
    public PersonalPortion? Portion { get; init; }
    public bool Pinned { get; init; }
    public string[] Collections { get; init; } = [];

    internal bool IsValid => (Portion?.IsValid ?? true) && Collections is { Length: <= 30 }
        && Collections.All(x => x is { Length: > 0 and <= 36 } && x == x.Trim() && !x.Any(char.IsControl))
        && Collections.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Collections.Length;

    internal FoodPreference Toggle(string collection) => this with
    {
        Collections = Collections.Contains(collection, StringComparer.OrdinalIgnoreCase)
            ? Collections.Where(name => !name.Equals(collection, StringComparison.OrdinalIgnoreCase)).ToArray()
            : [..Collections, collection]
    };
}

internal sealed record FoodPreferences
{
    public Dictionary<string, FoodPreference> Items { get; init; } = [];
    internal FoodPreference For(FoodFavorite? key) =>
        key is { } id && Items.TryGetValue(ProblemFood.KeyFor(id), out var value) ? value : new();
    internal bool IsValid => Items != null && Items.All(p => ProblemFood.ValidKey(p.Key) && p.Value?.IsValid == true);

    internal IEnumerable<string> Groups(IEnumerable<FoodFavorite> stars) => stars.SelectMany(k => For(k).Collections)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase);

    internal static RecipeIngredient Preferred(RecipeIngredient basis, PersonalPortion? choice, DiaryEntry? recent)
    {
        if (choice?.Apply(basis) is { } portion) return portion;
        if (recent?.HasPortion == true && FoodFavorite.ForEntry(recent) is { } key &&
            key == FoodFavorite.ForFood(basis.FoodId, basis.Nutrition.Details) && recent.Serving == basis.Serving)
        {
            var previous = ScanPortion.Ingredient(recent);
            return basis.ForPortion(previous.Amount, previous.Unit) ?? basis;
        }
        return basis;
    }
}

internal sealed record QuickLogReceipt(DateOnly Day, string Meal, DiaryEntry[] Added)
{
    internal int Generation { get; init; }
    internal bool CanUndo(IReadOnlyList<DiaryEntry> entries) =>
        Added.Length > 0 && Added.All(item => entries.Contains(item));
}

internal sealed record PastMeal(DateOnly Day, string Meal, int Count)
{
    public string Title => $"{Day:ddd, MMM d, yyyy} · {Meal}";
    public string Subtitle => Count == 1 ? "1 food" : $"{Count} foods";
}

internal sealed partial class DiaryStore
{
    internal FoodPreferences ReadFoodPreferences()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        return ReadFoodPreferences(cmd);
    }

    private static FoodPreferences ReadFoodPreferences(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT value FROM settings WHERE key='food_preferences';";
        if (cmd.ExecuteScalar() is not string json) return new();
        try
        {
            if (JsonSerializer.Deserialize(json, DiaryJsonContext.Default.FoodPreferences) is { IsValid: true } prefs)
                return prefs;
        }
        catch (JsonException ex) { throw new InvalidDataException("Unreadable serving or favorite settings.", ex); }
        throw new InvalidDataException("Invalid serving or favorite settings.");
    }

    internal FoodPreferences ChangeFoodPreference(FoodFavorite key, Func<FoodPreference, FoodPreference> change)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var prefs = ReadFoodPreferences(cmd);
        var edited = change(prefs.For(key));
        string id = ProblemFood.KeyFor(key);
        if (!ProblemFood.ValidKey(id) || !edited.IsValid) throw new InvalidDataException("Check the name, portion or collection limit.");
        if (edited.Portion == null && !edited.Pinned && edited.Collections.Length == 0) prefs.Items.Remove(id);
        else prefs.Items[id] = edited;
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES('food_preferences',$json) ON CONFLICT(key) DO UPDATE SET value=excluded.value;";
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(prefs, DiaryJsonContext.Default.FoodPreferences));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return prefs;
    }

    // Page through grouped rows without decoding the entire diary's nutrition.
    internal PastMeal[] PastMeals(DateOnly through, string? meal, int offset)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT day, meal, COUNT(*) FROM entries
            WHERE day <= $day AND ($meal IS NULL OR meal = $meal)
            GROUP BY day,meal ORDER BY day DESC, MIN(id) LIMIT 25 OFFSET $offset;
            """;
        cmd.Parameters.AddWithValue("$day", DayKey(through));
        cmd.Parameters.AddWithValue("$meal", (object?)meal ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$offset", offset);
        using var rows = cmd.ExecuteReader();
        var result = new List<PastMeal>();
        while (rows.Read()) result.Add(new(ReadDayKey(rows.GetString(0)), rows.GetString(1), rows.GetInt32(2)));
        return result.ToArray();
    }

    internal static DiaryEntry RepeatFood(DiaryEntry original, DateOnly day, string meal) =>
        new ScanPortion(ScanPortion.Ingredient(original)).Entry(day, meal);

    // Keep this separate from the scanner queue. A quick log must neither consume
    // unfinished Meal Builder work nor overwrite its undo record.
    internal QuickLogReceipt? LogReviewedFoods(ScanReview review, DiaryEntry[]? originals = null)
    {
        if (review.Destination != EntryDestination.Diary || review.Entries.Length == 0) return null;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (originals != null)
        {
            if (originals.Length != review.Entries.Length || originals.Select(e => e.Id).Distinct().Count() != originals.Length)
                return null;
            var source = ReadDay(db, originals[0].Day, tx).ToDictionary(e => e.Id);
            if (originals.Any(e => source.GetValueOrDefault(e.Id) != e)
                || !originals.Select(e => RepeatFood(e, review.Day, review.Meal)).SequenceEqual(review.Entries))
                return null;
        }
        var fresh = ReviewScans(db, tx, review.Entries, EntryDestination.Diary);
        if (!review.Existing.SequenceEqual(fresh.Existing) || review.Targets != fresh.Targets
            || !review.Checks.Alerts.SequenceEqual(fresh.Checks.Alerts)
            || !review.Checks.Details.SequenceEqual(fresh.Checks.Details)) return null;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = InsertEntry(EntryDestination.Diary).TrimEnd(';') + " RETURNING id;";
        var added = new List<DiaryEntry>();
        foreach (var entry in review.Entries)
        {
            cmd.Parameters.Clear();
            BindDatedFood(cmd, entry);
            if (cmd.ExecuteScalar() is not long id) throw new InvalidDataException("The food could not be saved.");
            added.Add(entry with { Id = id });
        }
        int generation = Volatile.Read(ref swapGeneration);
        tx.Commit();
        return new(review.Day, review.Meal, added.ToArray()) { Generation = generation };
    }

    internal bool UndoQuickLog(QuickLogReceipt receipt)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (receipt.Generation != Volatile.Read(ref swapGeneration) ||
            !receipt.CanUndo(ReadDay(db, receipt.Day, tx))) return false;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM entries WHERE day=$day AND id=$food;";
        cmd.Parameters.AddWithValue("$day", DayKey(receipt.Day));
        var id = cmd.Parameters.Add("$food", SqliteType.Integer);
        foreach (var food in receipt.Added)
        {
            id.Value = food.Id;
            if (cmd.ExecuteNonQuery() != 1) return false;
        }
        tx.Commit();
        return true;
    }
}
