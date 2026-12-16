namespace CalorieContext.Mobile;

internal sealed record DiaryMeasure(string Name, string Unit, Func<Nutrition, double?>? Read)
{
    internal static readonly DiaryMeasure[] Options =
    [
        new("Calories", "kcal", n => n.Calories),
        new("Sodium", "mg", n => n.Details.Sodium),
        new("Carbs", "g", n => n.Carbs),
        new("Protein", "g", n => n.Protein),
        new("Fat", "g", n => n.Fat),
        new("Saturated fat", "g", n => n.Details.SaturatedFat),
        new("Fiber", "g", n => n.Details.Fiber),
        new("Total sugars", "g", n => n.Details.TotalSugars),
        new("Potassium", "mg", n => n.Details.Potassium),
        new("Water", "mL", null)
    ];

    internal static int DefaultIndex(BioMetric metric) => metric switch
    {
        BioMetric.Pressure => 1, BioMetric.Glucose => 2, BioMetric.HeartRate => Options.Length - 1,
        _ => 0
    };
}

internal sealed record DiaryComparisonDay(DateOnly Day, LoggedNutrient Total, DiaryMeasure Measure)
{
    // The chart distinguishes a known zero from missing food, a missing field and incomplete coverage.
    internal double? Bar => Total is { EntryCount: > 0, IsComplete: true } ? Total.Subtotal : null;
    internal string Display => Total.EntryCount > 0 && Total.Subtotal is double amount ?
        DiaryTargets.Format(amount, Measure.Unit) + (Total.IsComplete ? "" : " known") : "—";
    internal string Coverage => Measure.Read == null
        ? Total.EntryCount == 0 ? "No water logged" : "Water logged"
        : Total.EntryCount == 0 ? "No food logged"
        : !Total.IsComplete ? $"Partial · {Total.KnownEntries} of {Total.EntryCount} foods reported"
        : Total.EntryCount == 1 ? "1 food logged" : $"{Total.EntryCount} foods logged";
}

internal sealed record BiometricComparison(BiometricHistory History, ILookup<DateOnly, DiaryEntry> Foods,
    IReadOnlyDictionary<DateOnly, long> Water)
{
    internal DiaryComparisonDay[] Compare(DiaryMeasure measure)
    {
        var days = new DiaryComparisonDay[History.Last.DayNumber - History.First.DayNumber + 1];
        for (int i = 0; i < days.Length; i++)
        {
            var day = History.First.AddDays(i);
            var total = measure.Read != null ? LoggedNutrient.ForDay(Foods[day], measure.Read) :
                Water.TryGetValue(day, out long ml) ? new LoggedNutrient(ml, 1, 1) : default;
            days[i] = new(day, total, measure);
        }
        return days;
    }

    internal static DateOnly DayAt(DateOnly first, DateOnly last, double fraction) =>
        first.AddDays((int)Math.Round((last.DayNumber - first.DayNumber) * Math.Clamp(fraction, 0, 1)));
}

internal sealed partial class DiaryStore
{
    internal BiometricComparison ReadBiometricComparison(DateOnly last, int days)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var history = ReadBiometrics(db, tx, last, days);
        var foods = ReadDiaryRange(db, tx, history.First, last).ToLookup(e => e.Day);
        var water = ReadWeekWater(db, tx, history.First, last).ToDictionary(e => e.Day, e => e.Millilitres);
        return new(history, foods, water);
    }
}
