using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal sealed record MealSwapUndo(string Name, MealSwapChange[] Meals,
    (MealPlanWeek Week, ShoppingItem[] Before, ShoppingItem[] After)[] Lists, bool IncludesPortions = false)
{
    internal bool Matches(IEnumerable<DiaryEntry> drafts)
    {
        var rows = drafts.ToLookup(f => (f.Day, f.Meal));
        return Meals.Any(c => rows[(c.Before.Day, c.Before.Meal)].SequenceEqual(c.After));
    }
}

internal sealed partial class DiaryStore
{
    private MealSwapUndo? lastMealSwap;
    internal MealSwapUndo? LastMealSwap => Volatile.Read(ref lastMealSwap);
    internal void DismissMealSwap(MealSwapUndo undo) => Interlocked.CompareExchange(ref lastMealSwap, null, undo);

    internal MealSwapMenu? ReadMealSwapMenu(PlannedMeal original, DateOnly today)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return ReadMealSwapMenu(db, tx, original, today);
    }

    private MealSwapMenu? ReadMealSwapMenu(SqliteConnection db, SqliteTransaction tx, PlannedMeal original, DateOnly today)
    {
        var plan = ReadMealPlan(db, tx, original.Day);
        if (original.Foods.Length == 0 || original.Foods.Any(f => f.HasLeftover) ||
            !plan.Draft.Where(f => f.Meal == original.Meal).SequenceEqual(original.Foods)) return null;

        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"""
            SELECT {DraftColumns} FROM planned_entries
            WHERE meal=$meal AND day>$day AND day>=$today ORDER BY day,id;
            """;
        command.Parameters.AddWithValue("$meal", original.Meal);
        command.Parameters.AddWithValue("$day", DayKey(original.Day));
        command.Parameters.AddWithValue("$today", DayKey(today));
        var repeats = PlannedMeal.Groups(ReadEntries(command, EntryDestination.Draft))
            .Where(group => original.SamePortions(group.Foods)).ToArray();
        return LoadSwapOptions(db, tx, original, today, plan, repeats);
    }

    private MealSwapMenu LoadSwapOptions(SqliteConnection db, SqliteTransaction tx, PlannedMeal original,
        DateOnly today, MealPlan plan, PlannedMeal[] repeats)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        // Load saved portions in one pass, keeping their stored nutrition and serving data.
        string columns = string.Join(", ", FoodColumns.Split(", ").Select(column => "i." + column));
        command.CommandText = $"""
            SELECT 0, $day, $meal, {columns}, m.id, m.name
            FROM saved_meals m JOIN saved_meal_items i ON i.meal_id=m.id ORDER BY m.id, i.position;
            """;
        command.Parameters.AddWithValue("$meal", original.Meal);
        command.Parameters.AddWithValue("$day", DayKey(original.Day));
        var portions = new List<(long Id, string Name, DiaryEntry Food)>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) portions.Add((rows.GetInt64(13), rows.GetString(14), ReadEntry(rows)));
        var saved = portions.GroupBy(p => (p.Id, p.Name)).Select(g =>
            (g.Key.Id, g.Key.Name, g.Select(p => p.Food).ToArray())).ToArray();
        command.Parameters.Clear();
        return new(original, today, plan, repeats, ReadRecipes(command).ToDictionary(r => r.Id), saved,
            ReadPantry(command).ToArray(), ReadHealthAdvisorSettings(db, tx), ReadProblemFoods(command).ToArray(),
            ReadDiaryNutrients(db, tx).ToArray(), Volatile.Read(ref swapGeneration));
    }

    internal MealSwapPreview? PreviewMealSwap(MealSwapMenu menu, MealAlternative choice, SwapGoal goal, double servings,
        IEnumerable<DateOnly> additional)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        return PreviewMealSwap(db, tx, menu, choice, goal, servings, additional);
    }

    private static MealSwapPreview? PreviewMealSwap(SqliteConnection db, SqliteTransaction tx, MealSwapMenu menu,
        MealAlternative choice, SwapGoal goal, double servings, IEnumerable<DateOnly> additional)
    {
        var dates = additional.ToHashSet();
        var selected = menu.Repeats.Where(r => dates.Contains(r.Day)).Prepend(menu.Original).ToArray();
        if (selected.Length != dates.Count + 1) return null;
        var stock = menu.Stock.ToDictionary(p => p.Id);
        var weeks = new List<MealSwapWeek>();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        foreach (var group in selected.GroupBy(m => MealPlanWeek.Containing(m.Day)).OrderBy(g => g.Key.First))
        {
            var days = ReadMealPlanWeek(db, tx, group.Key).ToArray();
            foreach (var item in group)
            {
                var current = days.Single(d => d.Day == item.Day);
                if (!current.Draft.Where(f => f.Meal == item.Meal).SequenceEqual(item.Foods)) return null;
            }
            command.Parameters.Clear();
            weeks.Add(MealSwapWeek.Build(menu, choice, group.Key, days, group.ToArray(),
                ReadSavedItems(command, group.Key).ToArray(), stock));
        }
        return new(menu, choice, goal, servings, weeks.ToArray());
    }

    internal bool TrySwapMeal(MealSwapPreview preview, DateOnly today, bool refreshLists)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var menu = preview.Menu;
        var fresh = ReadMealSwapMenu(db, tx, menu.Original, today);
        if (fresh == null || !fresh.SameSettings(menu)) return false;
        var choice = fresh.Rank(preview.Goal, preview.Servings).SingleOrDefault(c => c.Key == preview.Choice.Key);
        if (choice == null || !choice.SameAs(preview.Choice)) return false;

        var dates = preview.Changes.Select(c => c.Before.Day).Where(d => d != menu.Original.Day);
        var current = PreviewMealSwap(db, tx, fresh, choice, preview.Goal, preview.Servings, dates);
        if (current == null || preview.Weeks.Length != current.Weeks.Length ||
            !current.Weeks.Zip(preview.Weeks).All(p => p.First.SameAs(p.Second))) return false;

        return CommitMealSwaps(db, tx, current.Weeks, refreshLists, choice.Name);
    }

    private bool CommitMealSwaps(SqliteConnection db, SqliteTransaction tx, IEnumerable<MealSwapWeek> weeks,
        bool refreshLists, string name, bool includesPortions = false)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var undo = new List<MealSwapChange>();
        var lists = new List<(MealPlanWeek, ShoppingItem[], ShoppingItem[])>();
        foreach (var week in weeks)
        {
            foreach (var change in week.Changes)
            {
                if (!ReplacePlannedMeal(command, change.Before, change.After)) return false;
                var stored = ReadDay(db, change.Before.Day, tx, EntryDestination.Draft)
                    .Where(f => f.Meal == change.Before.Meal).ToArray();
                if (!stored.Select(f => f with { Id = 0 }).SequenceEqual(change.After)) return false;
                undo.Add(change with { After = stored });
            }
            if (refreshLists && !week.Saved.SequenceEqual(week.Updated))
            {
                ReplaceShoppingItems(command, week.Week, week.Updated);
                lists.Add((week.Week, week.Saved, week.Updated));
            }
        }
        tx.Commit();
        Volatile.Write(ref lastSwap, null);
        Volatile.Write(ref lastMealSwap, new(name, undo.ToArray(), lists.ToArray(), includesPortions));
        return true;
    }

    internal bool TryUndoMealSwap(MealSwapUndo undo)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (!ReferenceEquals(undo, LastMealSwap)) return false;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        foreach (var (week, before, after) in undo.Lists)
        {
            command.Parameters.Clear();
            if (!ReadSavedItems(command, week).SequenceEqual(after)) return false;
            ReplaceShoppingItems(command, week, before);
        }
        foreach (var change in undo.Meals)
        {
            var original = change.Before;
            var rows = ReadDay(db, original.Day, tx, EntryDestination.Draft).Where(f => f.Meal == original.Meal);
            if (!rows.SequenceEqual(change.After) ||
                !ReplacePlannedMeal(command, original with { Foods = change.After }, original.Foods)) return false;
        }
        tx.Commit();
        DismissMealSwap(undo);
        return true;
    }

    // Call only after comparing every row inside the same write transaction. Restoring
    // the original IDs also restores display order among untouched meals on that day.
    private static bool ReplacePlannedMeal(SqliteCommand command, PlannedMeal from, DiaryEntry[] to)
    {
        command.Parameters.Clear();
        command.CommandText = "DELETE FROM planned_entries WHERE day=$day AND meal=$meal AND leftover_id IS NULL;";
        command.Parameters.AddWithValue("$day", DayKey(from.Day));
        command.Parameters.AddWithValue("$meal", from.Meal);
        if (command.ExecuteNonQuery() != from.Foods.Length) return false;
        foreach (var food in to)
        {
            command.CommandText = food.Id == 0 ? InsertEntry(EntryDestination.Draft) : $"""
                INSERT INTO planned_entries ({EntryColumns})
                VALUES ($id,$day,$meal,$name,$grams,$food,$calories,$protein,$carbs,$fat,$serving,$quantity,$details);
                """;
            WriteEntry(command, food);
        }
        return true;
    }
}
