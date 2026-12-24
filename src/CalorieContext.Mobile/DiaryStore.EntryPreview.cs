using CalorieContext.Core;
using NutritionDiary.Wpf;

namespace CalorieContext.Mobile;

internal sealed record EntryPreview(IReadOnlyList<DiaryEntry> Entries, HealthAdvisorSettings Advisor,
    GoalBaseline[] Goals, GoalBaseline[] RecipeLimits, bool? Favorite, bool ProblemFood);

internal sealed partial class DiaryStore
{
    internal int EntryGeneration => Volatile.Read(ref swapGeneration);

    // A receipt, draft or dashboard row may have changed while the editor was open.
    // Only the problem-food highlight is a display property, not part of the saved row.
    internal bool TryChangeEntry(DiaryEntry original, DiaryEntry? replacement, EntryDestination destination, int generation)
    {
        if (original.Id <= 0 || original.HasLeftover || !Enum.IsDefined(destination) ||
            replacement != null && (replacement.Id != original.Id || replacement.Day != original.Day || replacement.HasLeftover))
            return false;

        using var db = Open();
        using var tx = db.BeginTransaction();
        if (generation != EntryGeneration) return false;
        var rows = ReadDay(db, original.Day, tx, destination);
        if (!rows.Contains(original with { IsProblemFood = false })) return false;
        if (replacement != null) Save(db, tx, replacement, destination);
        else if (!DeleteEntry(db, tx, original, destination)) return false;
        else if (destination == EntryDestination.Draft && rows.Count == 1)
            MealDraftSyncStorage.RecordLoggedDraft(tx, original.Day);
        tx.Commit();
        return true;
    }

    // One consistent read for the portion editor. No SQLite objects or UI controls
    // cross the thread boundary, and a pending scan is never persisted here.
    internal EntryPreview ReadEntryPreview(DateOnly day, EntryDestination destination, long? replacingId,
        FoodFavorite? favorite, string? problemKey, DiaryEntry[]? pending)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var entries = ReadEntryContext(db, tx, day, destination, replacingId);
        if (pending is { Length: > 0 }) entries = [.. entries, .. pending];
        var advisor = ReadHealthAdvisorSettings(db, tx);
        var limits = GoalBaseline.AdvisorLimits(advisor);
        var targets = DailyNutrientTarget.Combine(new ReportStorage(db).ReadGoals(tx), limits);
        return new(entries, advisor, GoalBaseline.For(targets.Select(g => g.Target), entries),
            GoalBaseline.For(limits.Where(l => l.Field < 4), entries),
            favorite is { } key ? ReadFavoriteState(db, tx, key) : null,
            problemKey != null && IsProblemFood(db, tx, problemKey));
    }
}
