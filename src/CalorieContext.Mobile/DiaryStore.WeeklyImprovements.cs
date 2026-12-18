using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed partial class DiaryStore
{
    internal WeeklyImprovements? ReadWeeklyImprovements(MealPlanWeek week, DateOnly today, WeekFocus focus, WeekMethod method)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadWeeklyImprovements(db, tx, week, today, focus, method);
    }

    private WeeklyImprovements? ReadWeeklyImprovements(SqliteConnection db, SqliteTransaction tx,
        MealPlanWeek week, DateOnly today, WeekFocus focus, WeekMethod method)
    {
        var days = ReadMealPlanWeek(db, tx, week).ToArray();
        var first = PlannedMeal.Groups(days.Where(d => d.Day >= today).SelectMany(d => d.Draft)).FirstOrDefault();
        if (first == null) return null;
        // Share recipes, saved foods and checks across all meal slots in this snapshot.
        var menu = LoadSwapOptions(db, tx, first, today, days.Single(d => d.Day == first.Day).Plan, []);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        return new(week, days, ReadSavedItems(command, week).ToArray(), menu, focus, method);
    }

    internal bool TryImproveWeek(WeekPreview preview, DateOnly today, bool refreshList)
    {
        if (preview.Selected.Length == 0) return false;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var previous = preview.Source;
        var fresh = ReadWeeklyImprovements(db, tx, previous.Week, today, previous.Focus, previous.Method);
        if (fresh == null || !fresh.Menu.SameSettings(previous.Menu)) return false;

        // Re-evaluate the chosen portions and their ingredients under the write lock.
        // Never silently substitute a newly preferred suggestion.
        var current = preview.Selected.All(s => s.IsAdjustment) ? null : fresh.Suggest().ToDictionary(s => s.Meal.Day);
        var dates = new HashSet<DateOnly>();
        var selected = new List<WeekSuggestion>();
        foreach (var pick in preview.Selected)
        {
            if (!dates.Add(pick.Meal.Day)) return false;
            // Manual amounts need not be the automatic recommendation. Rebuild from
            // the original database rows and run the active checks on the edited meal.
            var match = pick.IsAdjustment
                ? fresh.Editor(pick.Meal)?.Evaluate(pick.Choice.Foods.Select(PortionAdjustment.Amount).ToArray())?.Pick
                : current?.GetValueOrDefault(pick.Meal.Day);
            if (match == null || match.Meal.Meal != pick.Meal.Meal ||
                !match.Meal.Foods.SequenceEqual(pick.Meal.Foods) || !match.Choice.SameAs(pick.Choice)) return false;
            selected.Add(match);
        }
        var reviewed = fresh.Preview(selected.ToArray());
        if (!reviewed.Week.SameAs(preview.Week)) return false;
        return CommitMealSwaps(db, tx, [reviewed.Week], refreshList,
            selected.Count == 1 ? selected[0].Choice.Name : "Weekly review", selected.Any(s => s.IsAdjustment));
    }
}
