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
    // Existing backups contain only Portion, the current default.
    public PersonalPortion[] OtherPortions { get; init; } = [];
    internal IEnumerable<PersonalPortion> Library => Portion is null ? OtherPortions : OtherPortions.Prepend(Portion);
    internal const int PortionLimit = 12;

    internal FoodPreference Use(PersonalPortion selected) => this with
    {
        Portion = selected,
        OtherPortions = Library.Where(p => !string.Equals(p.Label, selected.Label, StringComparison.OrdinalIgnoreCase)).ToArray()
    };

    internal FoodPreference Remove(PersonalPortion item) => this with
    {
        Portion = Portion == item ? null : Portion,
        OtherPortions = OtherPortions.Where(p => p != item).ToArray()
    };

    internal FoodPreference UseRecent() => this with { Portion = null, OtherPortions = Library.ToArray() };
    public bool Pinned { get; init; }
    public string[] Collections { get; init; } = [];

    internal bool IsValid => OtherPortions != null && Library.Count() <= PortionLimit && Library.All(p => p is { IsValid: true })
        && Library.Select(p => p.Label.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Library.Count()
        && Collections is { Length: <= 30 }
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
    internal static RecipeIngredient? AmountOnce(RecipeIngredient basis, string? text) =>
        basis.IsValid && Nutrition.TryParseOptionalAmount(text, basis.Amount, out var input) && input is > 0 &&
        basis.ForPortion(input.Value, basis.Unit) is { IsValid: true } result && Recipe.HasFiniteAmounts(result.Nutrition)
            ? result : null;

    internal static RecipeIngredient? ScaleOnce(RecipeIngredient basis, double factor) =>
        factor is .5 or 2 && basis.IsValid && basis.ForPortion(basis.Amount * factor, basis.Unit) is { IsValid: true } scaled
            ? scaled : null;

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
    internal int Occurrences { get; init; }
    internal string? Foods { get; init; }
    public string Title => $"{Day:ddd, MMM d, yyyy} · {Meal}";
    public string Subtitle => Occurrences > 1 ? $"{Occurrences} times · {Foods}" : Count == 1 ? "1 food" : $"{Count} foods";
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
        if (!edited.Library.Any() && !edited.Pinned && edited.Collections.Length == 0) prefs.Items.Remove(id);
        else prefs.Items[id] = edited;
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES('food_preferences',$json) ON CONFLICT(key) DO UPDATE SET value=excluded.value;";
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(prefs, DiaryJsonContext.Default.FoodPreferences));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return prefs;
    }

    // Each logged date contributes at least one meal. Bound the grouped sort to
    // the newest dates needed for this page, even in a multi-year diary.
    internal PastMeal[] PastMeals(DateOnly through, string? meal, int offset)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = meal == null ? """
            SELECT day, meal, COUNT(*) FROM entries
            WHERE day IN (SELECT DISTINCT day FROM entries WHERE day <= $day
                          ORDER BY day DESC LIMIT 25 + $offset)
            GROUP BY day,meal ORDER BY day DESC, MIN(id) LIMIT 25 OFFSET $offset;
            """ : """
            SELECT day, $meal, COUNT(*) FROM entries
            WHERE day <= $day AND meal = $meal
            GROUP BY day ORDER BY day DESC LIMIT 25 OFFSET $offset;
            """;
        cmd.Parameters.AddWithValue("$day", DayKey(through));
        if (meal != null) cmd.Parameters.AddWithValue("$meal", meal);
        cmd.Parameters.AddWithValue("$offset", Math.Max(0, offset));
        using var rows = cmd.ExecuteReader();
        var result = new List<PastMeal>();
        while (rows.Read()) result.Add(new(ReadDayKey(rows.GetString(0)), rows.GetString(1), rows.GetInt32(2)));
        return result.ToArray();
    }

    // Same items in a different order or with different portions still form the same meal.
    // Suggest the most recent example, leaving changes to the user's review.
    internal PastMeal[] FrequentMeals(DateOnly through, string? meal)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var entries = ReadDiaryRange(db, tx, through.AddDays(-Math.Min(89, through.DayNumber)), through);
        return entries.Where(e => meal == null || e.Meal == meal)
            .GroupBy(e => (e.Day, e.Meal))
            .GroupBy(g => (g.Key.Meal, Foods: string.Concat(g.Select(RepeatKey).Order(StringComparer.Ordinal)
                .Select(k => $"{k.Length}:{k}"))))
            .Where(g => g.Count() >= 2)
            .Select(g =>
            {
                var last = g.MaxBy(m => m.Key.Day)!;
                return new PastMeal(last.Key.Day, last.Key.Meal, last.Count())
                {
                    Occurrences = g.Count(),
                    Foods = string.Join(", ", last.Select(e => e.Name).Take(3)) + (last.Count() > 3 ? "…" : "")
                };
            })
            .OrderByDescending(x => x.Occurrences).ThenByDescending(x => x.Day).Take(12).ToArray();
    }

    private static string RepeatKey(DiaryEntry entry) =>
        ProblemFood.KeyFor(entry) ?? "Manual:" + entry.Name.Trim().ToUpperInvariant();

    internal static bool HasDuplicate(IEnumerable<DiaryEntry> selected, IEnumerable<DiaryEntry> existing) =>
        selected.Any(item => existing.Any(e => e.Meal == item.Meal &&
            (RepeatKey(e) == RepeatKey(item) || string.Equals(e.Name.Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase))));

    internal static DiaryEntry RepeatFood(DiaryEntry original, DateOnly day, string meal, double? amount = null)
    {
        var food = ScanPortion.Ingredient(original);
        if (amount.HasValue && amount != food.Amount)
            food = food.ForPortion(amount.Value, food.Unit) ?? throw new InvalidDataException("Check the serving amount.");
        return new ScanPortion(food).Entry(day, meal);
    }

    // Keep this separate from the scanner queue. A quick log must neither consume
    // unfinished Meal Builder work nor overwrite its undo record.
    internal QuickLogReceipt? LogReviewedFoods(ScanReview review, DiaryEntry[]? originals = null)
    {
        if (review.Destination != EntryDestination.Diary || review.Entries.Length == 0) return null;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (review.Generation != EntryGeneration) return null;
        if (originals != null)
        {
            if (originals.Length != review.Entries.Length || originals.Select(e => e.Id).Distinct().Count() != originals.Length)
                return null;
            var source = ReadDay(db, originals[0].Day, tx).ToDictionary(e => e.Id);
            if (originals.Any(e => source.GetValueOrDefault(e.Id) != e)
                || !originals.Zip(review.Entries).All(pair => RepeatFood(pair.First, review.Day, review.Meal,
                    pair.Second.Grams ?? pair.Second.Quantity) == pair.Second))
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
        CommitFoodLog(tx, review.Day, added.Count);
        return new(review.Day, review.Meal, added.ToArray()) { Generation = generation };
    }

    internal bool CanEditQuickLog(QuickLogReceipt receipt) =>
        receipt.Added.Length == 1 && receipt.Generation == Volatile.Read(ref swapGeneration) &&
        receipt.CanUndo(ReadDay(receipt.Day)) && receipt.Generation == Volatile.Read(ref swapGeneration);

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
