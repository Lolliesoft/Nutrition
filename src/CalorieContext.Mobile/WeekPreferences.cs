using System.Text.Json;
using System.Text.Json.Serialization;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;

namespace CalorieContext.Mobile;

internal enum PlanActivity { Standard, Workout, Rest }
internal enum MealPriority { Balanced, Protein, Carbs }

internal sealed record DayPreference([property: JsonRequired] PlanActivity Activity = PlanActivity.Standard,
    [property: JsonRequired] MealPriority Priority = MealPriority.Balanced, string? Workout = null)
{
    internal bool Valid => Enum.IsDefined(Activity) && Enum.IsDefined(Priority) &&
        (Workout == null || Activity == PlanActivity.Workout && Workout.Length is > 0 and <= 80 &&
            Workout == Workout.Trim() && !Workout.Any(char.IsControl));
    internal string Label => (Workout ?? Activity.ToString()) + " · " +
        (Priority == MealPriority.Balanced ? "Balanced" : $"{Priority} focus");
}

internal sealed record WeekOptions([property: JsonRequired] bool Familiar = false,
    [property: JsonRequired] bool Nutrients = false, [property: JsonRequired] bool Leftovers = false);

internal sealed record WeekSettings(WeekOptions Options, DayPreference[] Dates)
{
    internal bool Matches(WeekSettings other) => Options == other.Options && Dates.SequenceEqual(other.Dates);
}

internal sealed record WorkoutPattern(string Name, int Dates);
internal sealed record PlanningHints(DayPreference Preference, WeekOptions Options, PersonalGoal[] Goals,
    Dictionary<(string Id, string Meal), int> History, WorkoutPattern? Pattern)
{
    internal int Frequency(Recipe recipe, string meal) => History.GetValueOrDefault((recipe.Id, meal));
    internal double PreferenceScore(Recipe recipe, string meal)
    {
        int uses = Frequency(recipe, meal);
        return Options.Familiar && uses > 0 ? Math.Min(3, 1 + uses * 0.5) : 0;
    }

    // The preference changes the weight of a target already supplied by the user.
    // A scheduled workout does not itself create a calorie or macro target.
    internal double Weight(PlanMetric metric) => metric == PlanMetric.Calories ? 5 :
        (Preference.Priority == MealPriority.Protein && metric == PlanMetric.Protein ||
         Preference.Priority == MealPriority.Carbs && metric == PlanMetric.Carbs) ? 4 : 1;

    internal GoalBaseline[] Baselines(IEnumerable<DiaryEntry> entries) =>
        Options.Nutrients ? GoalBaseline.For(Goals, entries.ToArray()) : [];

    internal static double NutrientScore(GoalBaseline[] baselines, Nutrition portion)
    {
        if (baselines.Length == 0) return 0;
        double total = 0;
        foreach (var item in baselines)
        {
            var b = item.Balance;
            if (b.Target == null || b.Reported != b.Count) continue;
            if (item.Nutrient.Read(portion) is not double value) { total -= 0.5; continue; }
            double left = Math.Max(0, b.Target.Amount - b.Known);
            if (b.Target.Maximum)
                total -= value > left ? 3 : value / b.Target.Amount;
            else if (left > 0) total += 2 * Math.Min(1, value / left);
        }
        return total / baselines.Length;
    }
}

internal sealed partial class DiaryStore
{
    private const string MenuDayPrefix = "menu_day_";
    private const string MenuOptionsKey = "menu_preferences";

    private static DayPreference DecodePreference(string key, string value)
    {
        if (key != MenuDayPrefix + DayKey(ReadDayKey(key[MenuDayPrefix.Length..])) || value.Length > 2048)
            throw new InvalidDataException("Invalid planning date.");
        try
        {
            if (JsonSerializer.Deserialize(value, DiaryJsonContext.Default.DayPreference) is { Valid: true } day) return day;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid day preference.", ex); }
        throw new InvalidDataException("Invalid day preference.");
    }

    private static WeekSettings ReadWeekSettings(SqliteCommand command, MealPlanWeek? week)
    {
        command.Parameters.Clear();
        command.CommandText = "SELECT value FROM settings WHERE key=$key";
        command.Parameters.AddWithValue("$key", MenuOptionsKey);
        var options = new WeekOptions();
        if (command.ExecuteScalar() is { } saved)
        {
            try
            {
                if (saved is not string { Length: <= 256 } json ||
                    JsonSerializer.Deserialize(json, DiaryJsonContext.Default.WeekOptions) is not { } flags)
                    throw new InvalidDataException("Invalid meal preferences.");
                options = flags;
            }
            catch (JsonException ex) { throw new InvalidDataException("Invalid meal preferences.", ex); }
        }
        command.Parameters.Clear();
        command.CommandText = week is null ? "SELECT key,value FROM settings WHERE key GLOB 'menu_day_*'" :
            "SELECT key,value FROM settings WHERE key BETWEEN $start AND $end";
        var dates = new DayPreference[week is { } range ? range.Last.DayNumber - range.First.DayNumber + 1 : 0];
        Array.Fill(dates, new DayPreference());
        if (week is { } w)
        {
            command.Parameters.AddWithValue("$start", MenuDayPrefix + DayKey(w.First));
            command.Parameters.AddWithValue("$end", MenuDayPrefix + DayKey(w.Last));
        }
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not string key || rows.GetValue(1) is not string json)
                throw new InvalidDataException("Invalid planning preferences.");
            var pref = DecodePreference(key, json);
            if (week is { } bounds)
                dates[ReadDayKey(key[MenuDayPrefix.Length..]).DayNumber - bounds.First.DayNumber] = pref;
        }
        return new(options, dates);
    }

    internal bool SaveWeekSettings(MealPlanWeek week, WeekSettings expected, WeekSettings settings)
    {
        int size = week.Last.DayNumber - week.First.DayNumber + 1;
        if (size is < 1 or > 7 || settings.Dates.Length != size || settings.Dates.Any(d => !d.Valid))
            throw new InvalidDataException("Check the dates and workout names.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = tx;
        if (!ReadWeekSettings(command, week).Matches(expected)) return false;
        Write(MenuOptionsKey, JsonSerializer.Serialize(settings.Options, DiaryJsonContext.Default.WeekOptions));
        for (int i = 0; i < size; i++)
        {
            var day = settings.Dates[i];
            Write(MenuDayPrefix + DayKey(week.First.AddDays(i)), day == new DayPreference() ? null :
                JsonSerializer.Serialize(day, DiaryJsonContext.Default.DayPreference));
        }
        tx.Commit();
        return true;

        void Write(string key, string? json)
        {
            command.Parameters.Clear();
            command.CommandText = json == null ? "DELETE FROM settings WHERE key=$key" :
                "INSERT OR REPLACE INTO settings(key,value) VALUES($key,$value)";
            command.Parameters.AddWithValue("$key", key);
            if (json != null) command.Parameters.AddWithValue("$value", json);
            command.ExecuteNonQuery();
        }
    }

    private static PlanningHints[] ReadPlanningHints(SqliteCommand command, WeekSettings settings,
        MealPlanWeek week, DateOnly today)
    {
        var db = command.Connection!;
        var tx = command.Transaction!;
        var goals = new ReportStorage(db).ReadGoals(tx);
        var start = DateOnly.FromDayNumber(Math.Max(0, today.DayNumber - 28));
        var end = today > DateOnly.MinValue ? today.AddDays(-1) : today;
        var workouts = ReadWorkoutHistory(command, start, end).Entries;
        var workoutDays = workouts.Select(w => w.Activity.Day).ToHashSet();
        var meals = settings.Options.Familiar ? ReadDiaryRange(db, tx, start, end)
            .Where(e => e.Nutrition.Details.RecipeId != null).ToArray() : [];
        return settings.Dates.Select((pref, index) =>
        {
            var day = week.First.AddDays(index);
            var pattern = workouts.Where(w => w.Activity.Day.DayOfWeek == day.DayOfWeek)
                .GroupBy(w => w.Details?.Kind ?? w.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new WorkoutPattern(g.Key, g.Select(e => e.Activity.Day).Distinct().Count()))
                .Where(p => p.Dates >= 2 && p.Name.Length <= 80 && !p.Name.Any(char.IsControl))
                .OrderByDescending(p => p.Dates).ThenBy(p => p.Name).FirstOrDefault();
            var history = meals.Where(e => pref.Activity == PlanActivity.Standard ||
                    workoutDays.Contains(e.Day) == (pref.Activity == PlanActivity.Workout))
                .GroupBy(e => (e.Nutrition.Details.RecipeId!, e.Meal.EndsWith(" snack", StringComparison.OrdinalIgnoreCase) ? "Snacks" : e.Meal))
                .ToDictionary(g => g.Key, g => g.Select(e => e.Day).Distinct().Count());
            return new PlanningHints(pref, settings.Options, goals, history, pattern);
        }).ToArray();
    }
}

internal sealed record PrepBatch(string Name, Recipe? Scaled, DiaryEntry[] Meals)
{
    internal static PrepBatch[] From(SmartWeek week)
    {
        var recipes = week.Days[0].Recipes.ToDictionary(r => r.Id);
        var results = new List<PrepBatch>();
        var groups = week.Days.SelectMany(d => d.Existing.Draft)
            .Where(e => e.HasRecipe && !e.HasLeftover).GroupBy(e => e.Nutrition.Details.RecipeId!);
        foreach (var group in groups)
        {
            var meals = group.OrderBy(e => e.Day).ToArray();
            Recipe? scaled = null;
            if (recipes.TryGetValue(group.Key, out var recipe))
            {
                var batch = recipe.BatchNutrition;
                double total = 0;
                foreach (var entry in meals)
                {
                    var unit = entry.Grams != null ? PortionUnit.Grams : PortionUnit.Servings;
                    var portions = entry.Grams != null ? entry.Grams / recipe.GramsPerServing : entry.Quantity;
                    if (portions is not > 0 || !double.IsFinite(portions.Value) || recipe.Name != entry.Name ||
                        recipe.ForDiary(entry.Day, entry.Meal, batch, (entry.Grams ?? entry.Quantity)!.Value, unit).Nutrition != entry.Nutrition)
                    {
                        total = 0;
                        break;
                    }
                    total += portions.Value;
                }
                if (total > 0) scaled = recipe.ScaleToServings(total);
            }
            results.Add(new(meals[0].Name, scaled, meals));
        }
        return results.OrderBy(r => r.Meals[0].Day).ThenBy(r => r.Name).ToArray();
    }
}

internal sealed partial class DiaryStore
{
    private static GroceryLine EstimateLine(ShoppingItem item) =>
        new(item.Name.Trim(), item.Quantity?.Unit.Trim() ?? "?", GroceryLine.Quantity(item.Quantity?.Amount));

    internal GrocerySheet ShoppingEstimate(MealPlanWeek week, IEnumerable<ShoppingItem> items)
    {
        var lines = GroceryLine.Group(items.Where(i => !i.IsDone).Select(EstimateLine));
        using var db = Open();
        return new(1, week.First, week.Last, GroceryStorage.Load(db, lines));
    }

    internal bool SaveGroceryPacks(GroceryLine original, PackageOptions? packages)
    {
        using var db = Open();
        return GroceryStorage.Save(db, original, packages);
    }
}
