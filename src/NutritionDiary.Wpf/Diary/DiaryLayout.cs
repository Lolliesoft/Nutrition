using System.Globalization;
using System.IO;
using System.Text.Json;

namespace NutritionDiary.Wpf;

internal enum SnackLayout { BetweenMeals, Together, AfterMeals }

internal sealed record DiaryNutrient(int Index, string Key, string Name, string Unit, int MinimumWidth)
{
    internal const int FibreIndex = 4;
    public string Label => Unit.Length == 0 ? Name : $"{Name} ({Unit})";
    public string ShortName => Key == "satfat" ? "Sat. fat" : Name;

    // The indices follow Nutrients.DiaryValues().
    public static IReadOnlyList<DiaryNutrient> All { get; } =
    [
        new(0, "calories", "Calories", "", 60),
        new(1, "carbs", "Carbs", "g", 54),
        new(2, "fat", "Fat", "g", 50),
        new(3, "protein", "Protein", "g", 58),
        new(FibreIndex, "fiber", "Fibre", "g", 54),
        new(5, "satfat", "Saturated fat", "g", 72),
        new(6, "cholesterol", "Cholesterol", "mg", 82),
        new(7, "sodium", "Sodium", "mg", 62),
        new(8, "sugar", "Sugar", "g", 54),
        new(9, "calcium", "Calcium", "mg", 62),
        new(10, "added-sugars", "Added sugars", "g", 94),
        new(11, "oxalate", "Est. oxalate", "mg", 96),
        new(12, "potassium", "Potassium", "mg", 96),
        new(13, "phosphorus", "Phosphorus", "mg", 106)
    ];

    public static string Format(double? value) => value is double number && double.IsFinite(number)
        ? number.ToString("0.##", CultureInfo.CurrentCulture)
        : "—";
}

internal sealed record DiaryColumnPreference(string Key, bool Visible, double? Width = null)
{
    internal DiaryNutrient Nutrient => DiaryNutrient.All.First(nutrient => nutrient.Key == Key);
}

internal sealed record DiaryLayout(IReadOnlyList<DiaryColumnPreference> Columns, SnackLayout Snacks, double? FoodWidth = null)
{
    internal const double MinimumFoodWidth = 164;
    internal const double MaximumFoodWidth = 720;
    internal const double MaximumNutrientWidth = 300;
    const string FileName = "diary-layout.json";

    public static DiaryLayout Default { get; } = CreateDefault();

    static DiaryLayout CreateDefault()
    {
        string[] visible = ["calories", "protein", "carbs", "fat", "fiber", "sodium"];
        var columns = visible.Select(key => new DiaryColumnPreference(key, true))
            .Concat(DiaryNutrient.All.Where(n => !visible.Contains(n.Key)).Select(n => new DiaryColumnPreference(n.Key, false)));
        return new(columns.ToArray(), SnackLayout.BetweenMeals);
    }

    public DiaryLayout FitColumns() =>
        this with { FoodWidth = null, Columns = Columns.Select(column => column with { Width = null }).ToArray() };

    internal DiaryLayout Normalize()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var columns = new List<DiaryColumnPreference>();
        foreach (var column in Columns ?? [])
        {
            if (column == null || DiaryNutrient.All.FirstOrDefault(nutrient => nutrient.Key == column.Key) is not { } nutrient
                || !seen.Add(nutrient.Key))
                continue;
            columns.Add(column with { Width = ValidWidth(column.Width, nutrient.MinimumWidth, MaximumNutrientWidth) });
        }
        columns.AddRange(Default.Columns.Where(column => !seen.Contains(column.Key)));
        return new(columns, Enum.IsDefined(Snacks) ? Snacks : Default.Snacks,
            ValidWidth(FoodWidth, MinimumFoodWidth, MaximumFoodWidth));
    }

    static double? ValidWidth(double? width, double minimum, double maximum) =>
        width is double number && double.IsFinite(number) && number > 0 ? Math.Clamp(number, minimum, maximum) : null;

    public static DiaryLayout Load(string diaryPath)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(diaryPath)!, FileName);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize<DiaryLayout>(stream)?.Normalize() ?? Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Default;
        }
    }

    public void Save(string diaryPath)
    {
        var directory = Path.GetDirectoryName(diaryPath)!;
        var staging = Path.Combine(directory, $".{Guid.NewGuid():N}.diary-layout.tmp");
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, this);
            File.Move(staging, Path.Combine(directory, FileName), overwrite: true);
        }
        finally { File.Delete(staging); }
    }
}

internal readonly record struct DiaryFibreTotal(double? Grams, int Recorded, int FoodCount)
{
    public bool IsPartial => Grams.HasValue && Recorded < FoodCount;
    public string Display => DiaryNutrient.Format(Grams) + (IsPartial ? "*" : "");
    public string? CoverageNote => IsPartial ? $"Partial fibre subtotal from {Recorded:N0} of {FoodCount:N0} foods." : null;

    public static DiaryFibreTotal From(IReadOnlyCollection<DiaryEntry> entries)
    {
        double grams = 0;
        int recorded = 0;
        foreach (var entry in entries)
        {
            if (entry.Fiber is not double amount || !double.IsFinite(amount) || amount < 0) continue;
            grams += amount;
            recorded++;
        }

        bool known = (recorded > 0 || entries.Count == 0) && double.IsFinite(grams);
        return new(known ? grams : null, recorded, entries.Count);
    }
}

internal sealed record DiaryMealSection(string Name, IReadOnlyList<string> Meals, IReadOnlyList<DiaryEntry> Entries)
{
    public bool Combined => Meals.Count > 1;
    public Nutrients? Total => Entries.Count == 0 ? null : Nutrients.Sum(Entries.Select(entry => entry.Nutrition));
    public DiaryFibreTotal Fibre => DiaryFibreTotal.From(Entries);
}

internal static class DiaryMeals
{
    public const string LegacySnacks = "Snacks";
    public static IReadOnlyList<string> TimedSnacks { get; } = ["Morning snack", "Afternoon snack", "Evening snack"];
    public static IReadOnlyList<string> MainMeals { get; } = ["Breakfast", "Lunch", "Dinner"];
    public static IReadOnlyList<string> InDayOrder { get; } =
        MainMeals.Zip(TimedSnacks, (meal, snack) => new[] { meal, snack }).SelectMany(pair => pair).ToArray();

    public static string DisplayName(string meal) => meal == LegacySnacks ? "Snacks (no time)" : meal;

    public static IReadOnlyList<DiaryMealSection> Group(IReadOnlyList<DiaryEntry> entries, SnackLayout layout)
    {
        var byMeal = entries.ToLookup(entry => entry.Meal, StringComparer.Ordinal);
        var order = layout == SnackLayout.BetweenMeals ? InDayOrder : MainMeals;
        var sections = order.Select(meal => Section(meal, [meal])).ToList();
        if (layout == SnackLayout.Together)
            sections.Add(Section(LegacySnacks, TimedSnacks.Append(LegacySnacks).ToArray()));
        else if (layout == SnackLayout.AfterMeals)
            sections.AddRange(TimedSnacks.Select(meal => Section(meal, [meal])));

        foreach (var meal in byMeal.Select(group => group.Key))
        {
            if (InDayOrder.Contains(meal) || (layout == SnackLayout.Together && meal == LegacySnacks)) continue;
            sections.Add(Section(meal, [meal]));
        }
        return sections;

        DiaryMealSection Section(string label, IReadOnlyList<string> meals) =>
            new(label, meals, meals.SelectMany(meal => byMeal[meal]).ToArray());
    }
}
