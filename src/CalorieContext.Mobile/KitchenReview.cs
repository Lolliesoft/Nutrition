namespace CalorieContext.Mobile;

// All dates are user-entered best-before dates. Calendar dates are compared in local time.
internal sealed record KitchenDate(string Name, DateOnly Date, string Detail, PantryItem? Item, LeftoverBatch? Batch)
{
    internal static IReadOnlyList<KitchenDate> Review(DateOnly today, IEnumerable<PantryItem> pantry,
        IEnumerable<LeftoverBatch> batches)
    {
        var items = pantry.Where(p => p.IsDated(today)).Select(p =>
            new KitchenDate(p.Name, p.BestBefore!.Value, $"{p.Location} · {p.Display(p.Amount)}", p, null));
        var prepared = batches.Where(b => b.Remaining > 0 && b.BestBefore is { } date && date.DayNumber - today.DayNumber <= 7)
            .Select(b => new KitchenDate(b.Name, b.BestBefore!.Value,
                $"{b.Location} · Leftovers · {(b.PlanCount > 0 ? b.AvailableLabel : b.Quantity)}", null, b));
        return items.Concat(prepared).OrderBy(d => d.Date).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal string Label(DateOnly today) => (Date.DayNumber - today.DayNumber) switch
    {
        < 0 => $"Past date · {Date:MMM d, yyyy}",
        0 => "Best before today",
        1 => "Best before tomorrow",
        _ => $"Best before {Date:ddd, MMM d}"
    };

    internal static int ReminderCount(IEnumerable<KitchenDate> rows, DateOnly today, int daysAhead = 3) =>
        rows.Count(row => row.Date >= today && row.Date.DayNumber - today.DayNumber <= daysAhead);
}

internal readonly record struct PantryReminderSchedule(TimeOnly Time, int DaysAhead)
{
    internal static readonly int[] Windows = [0, 1, 3, 7];
    internal static PantryReminderSchedule FromSettings(int minute, int days) =>
        new(minute is >= 0 and < 1440 ? TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)) : new TimeOnly(9, 0),
            Windows.Contains(days) ? days : 3);

    internal static string WindowLabel(int days) => days switch
    {
        0 => "Today only",
        1 => "Today and tomorrow",
        _ => $"Today and the next {days} days"
    };

    internal string Description => $"{Time:t} · {WindowLabel(DaysAhead)}";

    // Rebuild a local clock time each day. On a spring-forward gap use the first valid minute.
    internal (DateTime Next, bool Due) Check(DateTime localNow, int lastSentDay, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(localNow);
        bool due = TimeOnly.FromDateTime(localNow) >= Time && lastSentDay != today.DayNumber;
        var next = (due || lastSentDay == today.DayNumber ? today.AddDays(1) : today).ToDateTime(Time);
        while (zone.IsInvalidTime(next))
            next = next.AddMinutes(1);
        return (next, due);
    }
}

internal sealed record MealIdea(string Name, string Reason, string Portion, DateOnly? UseSoon,
    RecipePlanPreview Preview, PantryRecipeMatch? Match, LeftoverBatch? Batch)
{
    internal bool Ready => Batch is not null || Match?.Ready == true;
    internal string EnergyAfter => PlanMetric.Calories.BalanceText(PlanMetric.Calories.After(Preview.Day, Preview.Portion))
        ?? (Preview.Day.Calories.HasTarget ? "Incomplete calorie data" : "No calorie target");

    internal static MealIdea[] Suggest(DateOnly today, DateOnly day, IReadOnlyList<PantryItem> items,
        IReadOnlyList<LeftoverBatch> batches, IReadOnlyList<Recipe> recipes, DiaryDaySummary projection)
    {
        var cutoff = PantryRecipeIndex.StockDate(today, day);
        var stock = new PantryRecipeIndex(items, cutoff);
        var ideas = new List<MealIdea>();
        foreach (var batch in batches)
        {
            if (day < batch.Cooked || batch.BestBefore < cutoff || batch.Available <= 0)
                continue;
            double servings = Math.Min(1, batch.Available);
            var soon = batch.BestBefore is DateOnly date && date.DayNumber - today.DayNumber <= 7
                ? batch.BestBefore : null;
            string reason = soon.HasValue ? $"Leftovers · Best before {soon:MMM d}" : $"Leftovers · {batch.AvailableLabel}";
            ideas.Add(new(batch.Name, reason, batch.Describe(servings), soon,
                new(projection, batch.PerServing.Scale(servings)), null, batch));
        }
        foreach (var recipe in recipes)
        {
            var match = stock.Match(recipe, 1, projection);
            // A single missing ingredient only counts as an idea if some stock actually matches.
            if (!match.Ready && !(match.OneShort && match.Checks.Any(c => c.Available > 0)))
                continue;
            var soon = match.Earliest is DateOnly date && date.DayNumber - today.DayNumber <= 7 ? match.Earliest : null;
            string reason = !match.Ready ? match.Hint : soon is null ? "All ingredients on hand"
                : $"Use {match.Checks.First(c => c.UseSoon == soon).Name} · Best before {soon:MMM d}";
            ideas.Add(new(recipe.Name, reason, match.Portions, soon, match.Preview!, match, null));
        }
        return ideas.OrderByDescending(i => i.Ready)
            .ThenBy(i => i.UseSoon ?? DateOnly.MaxValue)
            .ThenByDescending(i => i.Preview.FitsCalories)
            .ThenByDescending(i => i.Batch is not null)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}

internal sealed partial class DiaryStore
{
    // Reminders only need a count. Avoid decoding all recipe nutrition and reservations at startup.
    internal int CountKitchenReminders(DateOnly today, int daysAhead)
    {
        if (!PantryReminderSchedule.Windows.Contains(daysAhead))
            throw new ArgumentOutOfRangeException(nameof(daysAhead));
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM pantry_items WHERE amount > 0 AND best_before BETWEEN $today AND $end)
                 + (SELECT COUNT(*) FROM leftovers WHERE remaining > 0 AND best_before BETWEEN $today AND $end);
            """;
        command.Parameters.AddWithValue("$today", DayKey(today));
        command.Parameters.AddWithValue("$end", DayKey(DateOnly.FromDayNumber(Math.Min(today.DayNumber + daysAhead, DateOnly.MaxValue.DayNumber))));
        return Convert.ToInt32(command.ExecuteScalar());
    }

    internal IReadOnlyList<KitchenDate> ReadKitchenDates(DateOnly today)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        return KitchenDate.Review(today, ReadPantry(command), ReadLeftovers(command));
    }

    internal (MealIdea[] Ideas, DiaryProgress Calories) ReadMealIdeas(DateOnly today, DateOnly day)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var projection = ReadMealPlan(db, transaction, day).Project();
        var pantry = ReadPantry(command);
        var recipes = ReadRecipes(command);
        var batches = ReadLeftovers(command);
        transaction.Commit();
        return (MealIdea.Suggest(today, day, pantry, batches, recipes, projection), projection.Calories);
    }
}
