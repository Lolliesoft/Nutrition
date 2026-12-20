namespace CalorieContext.Core;

public readonly record struct MonthWindow(DateOnly Start, DateOnly End, DateOnly? Previous, DateOnly? PreviousEnd)
{
    public bool IsCustom { get; init; }
    public const int MaximumDays = 366;
    public static MonthWindow Custom(DateOnly start, DateOnly end, DateOnly compareStart, DateOnly compareEnd)
    {
        var result = new MonthWindow(start, end, compareStart, compareEnd) { IsCustom = true };
        result.Validate();
        return result;
    }

    public void Validate()
    {
        static void Check(DateOnly first, DateOnly last)
        {
            if (first > last) throw new ArgumentException("Each end date must be on or after its start date.");
            if (last.DayNumber - first.DayNumber >= MaximumDays)
                throw new ArgumentException($"Choose up to {MaximumDays} days in each period.");
        }
        Check(Start, End);
        if (Previous.HasValue != PreviousEnd.HasValue || IsCustom && Previous == null)
            throw new ArgumentException("Choose both comparison dates.");
        if (Previous is DateOnly previous && PreviousEnd is DateOnly last) Check(previous, last);
    }

    // Disjoint periods are read separately. Shared dates are read once and count in both periods.
    public IEnumerable<(DateOnly First, DateOnly Last)> Ranges()
    {
        Validate();
        if (Previous is not DateOnly a || PreviousEnd is not DateOnly b) { yield return (Start, End); yield break; }
        if (b < Start || End < a) { yield return (Start, End); yield return (a, b); yield break; }
        yield return (Start < a ? Start : a, End > b ? End : b);
    }

    public static MonthWindow FullMonths(DateOnly a, DateOnly b) =>
        Custom(new(a.Year, a.Month, 1), new(a.Year, a.Month, DateTime.DaysInMonth(a.Year, a.Month)),
            new(b.Year, b.Month, 1), new(b.Year, b.Month, DateTime.DaysInMonth(b.Year, b.Month)));

    public static MonthWindow Recent(DateOnly end, int days)
    {
        if (days < 1 || days > MaximumDays || end.DayNumber < days * 2 - 1)
            throw new ArgumentException("Choose a later date or a shorter range.");
        var start = end.AddDays(1 - days);
        return Custom(start, end, start.AddDays(-days), start.AddDays(-1));
    }

    public static MonthWindow For(DateOnly selected, DateOnly today)
    {
        var start = new DateOnly(selected.Year, selected.Month, 1);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
        DateOnly? previous = start == DateOnly.MinValue ? null : start.AddMonths(-1);
        DateOnly? previousEnd = previous == null ? null : start.AddDays(-1);
        if (today >= start && today < end)
        {
            end = today;
            if (previousEnd is { } last && today.Day < last.Day)
                previousEnd = previous!.Value.AddDays(today.Day - 1);
        }
        return new(start, end, previous, previousEnd);
    }

    public static string Dates(DateOnly first, DateOnly last) => first == last ? $"{first:MMM d, yyyy}" :
        first.Year == last.Year ? $"{first:MMM d} – {last:MMM d, yyyy}" : $"{first:MMM d, yyyy} – {last:MMM d, yyyy}";
    public string Period => Dates(Start, End);
    public string Against => Previous is DateOnly a && PreviousEnd is DateOnly b ? $"Compared with {Dates(a, b)}" : "No earlier month";
    public string FileName => IsCustom
        ? FormattableString.Invariant($"Nutrition-{Start:yyyy-MM-dd}_{End:yyyy-MM-dd}-vs-{Previous:yyyy-MM-dd}_{PreviousEnd:yyyy-MM-dd}.pdf")
        : FormattableString.Invariant($"Nutrition-{Start:yyyy-MM}.pdf");
}

public sealed record MissingFood(string Meal, string Name, string[] Missing)
{
    public long EntryId { get; init; }
    public bool Lacks(string measure) => Array.IndexOf(Missing, measure) >= 0;
}

public sealed record NutritionField(string Name, string Unit, string Property, string? WindowsColumn = null)
{
    // Names match the saved nutrition_details and additional_nutrients JSON snapshots.
    public static IReadOnlyList<NutritionField> Additional { get; } = [
        new("Sodium", "mg", "Sodium", "sodium"), new("Saturated fat", "g", "SaturatedFat", "satfat"),
        new("Cholesterol", "mg", "Cholesterol", "cholesterol"), new("Fibre", "g", "Fiber", "fiber"),
        new("Total sugars", "g", "TotalSugars", "sugar"), new("Added sugars", "g", "AddedSugars", "added_sugars"),
        new("Trans fat", "g", "TransFat"), new("Calcium", "mg", "Calcium", "calcium"),
        new("Potassium", "mg", "Potassium", "potassium"), new("Phosphorus", "mg", "Phosphorus", "phosphorus"),
        new("Iron", "mg", "Iron"), new("Magnesium", "mg", "Magnesium"), new("Zinc", "mg", "Zinc"),
        new("Selenium", "mcg", "Selenium"), new("Vitamin D", "mcg", "VitaminD"),
        new("Vitamin C", "mg", "VitaminC"), new("Vitamin B12", "mcg", "VitaminB12"),
        new("Total folate", "mcg", "TotalFolate"), new("Copper", "mg", "Copper"), new("Manganese", "mg", "Manganese")
    ];

    // Bit positions in the saved Corrections mask are permanent. Only append new fields.
    public static IReadOnlyList<NutritionField> Food { get; } = [
        new("Calories", "kcal", "Calories", "calories"), new("Protein", "g", "Protein", "protein"),
        new("Carbs", "g", "Carbs", "carbs"), new("Fat", "g", "Fat", "fat"), .. Additional
    ];
    public int Flag => 1 << Index;
    public int Index { get; } = Property switch
    {
        "Calories" => 0, "Protein" => 1, "Carbs" => 2, "Fat" => 3, "Sodium" => 4, "SaturatedFat" => 5,
        "Cholesterol" => 6, "Fiber" => 7, "TotalSugars" => 8, "AddedSugars" => 9, "TransFat" => 10,
        "Calcium" => 11, "Potassium" => 12, "Phosphorus" => 13, "Iron" => 14, "Magnesium" => 15,
        "Zinc" => 16, "Selenium" => 17, "VitaminD" => 18, "VitaminC" => 19, "VitaminB12" => 20,
        "TotalFolate" => 21, "Copper" => 22, "Manganese" => 23,
        _ => throw new ArgumentException("Unknown nutrient.")
    };
    public static string CorrectedNames(int mask) =>
        string.Join(", ", Food.Where(f => (f.Flag & mask) != 0).Select(f => f.Name));
    public override string ToString() => $"{Name} ({Unit})";
}

public sealed record NutritionDate(DateOnly Date, ScheduledMacros? Logged, ScheduledMacros? Plan, bool Saved,
    ScheduledValues Goal, long? Water)
{
    public IReadOnlyDictionary<string, double?> Nutrients { get; init; } = new Dictionary<string, double?>();
    public MissingFood[] Gaps { get; init; } = [];
    public RecordedPortion[] Portions { get; init; } = [];
    public bool HasData => Logged != null || Plan != null || Water != null;
    public string Source => Saved ? "Saved" : Plan != null ? "Draft" : "—";
}

public sealed record NutritionComparisonRow(string Name, string Unit, int LoggedDays, double? Logged,
    int PreviousDays, double? Previous, int TargetDays, double? MeanTarget, double? TowardTarget,
    int Pairs, double? Plan, double? Actual, int Above, int Below)
{
    public int MissingDays { get; init; }
    public int ComparisonMissingDays { get; init; }
    public bool HasGaps => MissingDays + ComparisonMissingDays != 0;
    public string GapCount => $"{MissingDays} / {ComparisonMissingDays}";
    public string GapSummary => $"Incomplete days · {MissingDays} selected, {ComparisonMissingDays} comparison";
    public static string Number(double? n) => n is double value && double.IsFinite(value) ? value.ToString("#,##0.#") : "—";
    public static string Delta(double? change)
    {
        if (change is not double d || !double.IsFinite(d)) return "—";
        double rounded = Math.Round(d, 1, MidpointRounding.AwayFromZero);
        return rounded == 0 ? "0" : (rounded < 0 ? "−" : "+") + Number(Math.Abs(rounded));
    }

    public string Measure => $"{Name} ({Unit})";
    public string Pattern => Pairs == 0 ? "No paired days" : Pairs < 3 ? "Fewer than 3 days" :
        Above * 3 >= Pairs * 2 ? $"Higher on {Above}/{Pairs}" :
        Below * 3 >= Pairs * 2 ? $"Lower on {Below}/{Pairs}" :
        (Pairs - Above - Below) * 3 >= Pairs * 2 ? $"Matched on {Pairs - Above - Below}/{Pairs}" : "Mixed";
}

public sealed record ComparisonTable(string Title, string Note, string[] Headers, int[] Widths, string[][] Rows);

public sealed record NutritionComparison(MonthWindow Window, NutritionComparisonRow[] Metrics, NutritionDate[] Days)
{
    public NutritionDate[] ComparisonDays { get; init; } = [];
    public IEnumerable<NutritionDate> GapDays(string measure, bool comparison) =>
        (comparison ? ComparisonDays : Days).Where(d => d.Gaps.Any(food => food.Lacks(measure)));

    public static NutritionComparison Create(MonthWindow window, IReadOnlyList<NutritionDate> readings,
        IReadOnlyList<NutritionField>? fields = null)
    {
        window.Validate();
        var current = readings.Where(d => d.Date >= window.Start && d.Date <= window.End).OrderBy(d => d.Date).ToArray();
        var previous = readings.Where(d => d.Date >= window.Previous && d.Date <= window.PreviousEnd).OrderBy(d => d.Date).ToArray();
        NutritionComparisonRow Compare(string name, string unit, Func<ScheduledMacros, double?>? read)
        {
            double? Logged(NutritionDate day) => read == null ? day.Water : day.Logged == null ? null : read(day.Logged);
            double? Goal(NutritionDate day) => read == null ? day.Goal.Water : read(day.Goal.Targets);
            var logged = current.Where(d => Logged(d) != null).ToArray();
            var earlier = previous.Where(d => Logged(d) != null).ToArray();
            var goals = logged.Where(d => Goal(d) != null).ToArray();
            var paired = logged.Where(d => d.Plan != null && read?.Invoke(d.Plan) != null)
                .Select(d => (Plan: read!(d.Plan!)!.Value, Actual: Logged(d)!.Value)).ToArray();
            int above = 0, below = 0;
            foreach (var pair in paired)
            {
                double diff = Math.Round(pair.Actual - pair.Plan, 1, MidpointRounding.AwayFromZero);
                if (diff > 0) above++;
                if (diff < 0) below++;
            }
            return new NutritionComparisonRow(name, unit, logged.Length, logged.Average(Logged), earlier.Length, earlier.Average(Logged),
                goals.Length, goals.Average(Goal), goals.Average(Logged), paired.Length,
                paired.Average(p => (double?)p.Plan), paired.Average(p => (double?)p.Actual), above, below)
            {
                MissingDays = read == null ? 0 : current.Count(d => d.Logged != null) - logged.Length,
                ComparisonMissingDays = read == null ? 0 : previous.Count(d => d.Logged != null) - earlier.Length
            };
        }

        NutritionComparisonRow Additional(NutritionField field)
        {
            double? Read(NutritionDate day) => day.Nutrients.GetValueOrDefault(field.Name);
            var selected = current.Where(d => d.Logged != null).Select(Read).ToArray();
            var other = previous.Where(d => d.Logged != null).Select(Read).ToArray();
            int gaps = selected.Count(n => n == null), otherGaps = other.Count(n => n == null);
            return new(field.Name, field.Unit, selected.Length - gaps, selected.Average(),
                other.Length - otherGaps, other.Average(), 0, null, null, 0, null, null, 0, 0)
                { MissingDays = gaps, ComparisonMissingDays = otherGaps };
        }

        return new(window, [
            Compare("Calories", "kcal", m => m.Calories), Compare("Protein", "g", m => m.Protein),
            Compare("Carbs", "g", m => m.Carbs), Compare("Fat", "g", m => m.Fat),
            Compare("Water", "mL", null), .. (fields ?? []).Select(Additional)], current)
            { ComparisonDays = previous };
    }

    public ComparisonTable[] Tables()
    {
        static string N(double? value) => NutritionComparisonRow.Number(value);
        static string Change(double? value) => NutritionComparisonRow.Delta(value);
        static string Mean(double? n, int count) => count == 0 ? "—" : $"{N(n)} ({count})";
        int saved = Days.Count(d => d.Saved);
        int draft = Days.Count(d => !d.Saved && d.Plan != null);
        var daily = Days.Where(d => d.HasData).ToArray();
        return [
            new("Daily averages", "Complete days in parentheses. Change is selected minus comparison. Gaps count food days missing this value (selected / comparison). Water uses recorded days. A dash means unavailable.",
                ["Measure", "Selected", "Comparison", "Change", "Gaps"], [136, 105, 109, 90, 88],
                Metrics.Where(m => m.LoggedDays + m.PreviousDays > 0 || m.HasGaps || m.Name == "Water")
                    .Select(m => new[] { m.Measure, Mean(m.Logged, m.LoggedDays), Mean(m.Previous, m.PreviousDays),
                        Change(m.Logged - m.Previous), m.Name == "Water" ? "—" : m.GapCount }).ToArray()),
            new("Planned vs. logged", $"Saved plans on {saved} days and live drafts on {draft}. Saved plans take priority. Averages use only days with both values. A pattern requires at least 3 days and agreement on two thirds of them.",
                ["Measure", "Plan", "Logged", "Gap", "Days", "Pattern"], [110, 77, 77, 73, 53, 138],
                Metrics.Take(4).Select(m => new[] { m.Measure, N(m.Plan), N(m.Actual), Change(m.Actual - m.Plan), $"{m.Pairs}", m.Pattern }).ToArray()),
            new("Daily targets", "Average logged amounts and targets on the same days. The gap is logged minus target, before activity adjustments.",
                ["Measure", "Target", "Logged", "Gap", "Days"], [140, 100, 104, 102, 82],
                Metrics.Take(5).Select(m => new[] { m.Measure, N(m.MeanTarget), N(m.TowardTarget), Change(m.TowardTarget - m.MeanTarget), $"{m.TargetDays}" }).ToArray()),
            new("Daily detail", daily.Length == 0 ? "No food, meal plans or water recorded in the selected period." :
                "Energy in kcal and water in mL. Plans are separate from food logged. Live drafts can still change.",
                ["Date", "Plan type", "Plan", "Logged", "Target", "Water"], [102, 80, 81, 86, 90, 89],
                daily.Select(d => new[] { d.Date.ToString(Window.Start.Year == Window.End.Year ? "MMM d" : "MMM d, yyyy"), d.Source, N(d.Plan?.Calories), N(d.Logged?.Calories),
                    N(d.Goal.Targets.Calories), N(d.Water) }).ToArray())
        ];
    }
}
