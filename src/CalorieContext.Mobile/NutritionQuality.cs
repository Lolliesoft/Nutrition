namespace CalorieContext.Mobile;

internal sealed record QualityMetric(DiaryNutrient Field, int Reported, int Total, int Complete, int Days)
{
    public string Name => Field.Name;
    public string Coverage => $"{Reported:N0}/{Total:N0} foods";
    public string Dates => $"{Complete}/{Days} days complete";
    public double Fraction => Total == 0 ? 0 : (double)Reported / Total;
    public string Percent => Fraction is > 0 and < 1
        ? $"{Math.Clamp((int)Math.Round(Fraction * 100), 1, 99)}%" : Fraction == 1 ? "100%" : Total == 0 ? "—" : "0%";
}

internal sealed record QualityGap(DiaryEntry Entry)
{
    public string Name => Entry.Name;
    public string Details => $"{Entry.Day:ddd, MMM d} · {Entry.Meal} · {Entry.PortionDescription ?? Entry.Energy}";
}

internal sealed record NutritionQuality(DateOnly From, DateOnly Through, IReadOnlyList<DiaryEntry> Entries)
{
    internal static readonly DiaryNutrient[] Fields = [SwapGoal.Calories, .. DiaryNutrient.Macros, .. DiaryNutrient.Optional];
    internal static bool Reported(DiaryNutrient field, Nutrition food) =>
        field.Read(food) is double n && double.IsFinite(n) && n >= 0;
    internal static int Count(Nutrition food) => Fields.Count(f => Reported(f, food));

    internal QualityMetric[] Coverage()
    {
        int days = Entries.DistinctBy(f => f.Day).Count();
        return Fields.Select(field =>
        {
            var missing = Entries.Where(e => !Reported(field, e.Nutrition)).ToArray();
            return new QualityMetric(field, Entries.Count - missing.Length, Entries.Count,
                days - missing.DistinctBy(f => f.Day).Count(), days);
        }).ToArray();
    }

    internal QualityGap[] Gaps(DiaryNutrient field) => Entries.Where(f => !Reported(field, f.Nutrition))
        .OrderByDescending(f => f.Day).ThenBy(f => f.Id).Select(f => new QualityGap(f)).ToArray();
}

internal sealed partial class DiaryStore
{
    internal NutritionQuality ReadNutritionQuality(DateOnly through, int days)
    {
        if (days is not (1 or 7 or 14 or 28)) throw new ArgumentOutOfRangeException(nameof(days));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        var from = BiometricHistory.Start(through, days);
        return new(from, through, ReadDiaryRange(db, tx, from, through));
    }
}
