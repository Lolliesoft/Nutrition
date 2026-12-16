namespace CalorieContext.Mobile;

// Entries are ordered by day, converted to the same display unit before comparison.
internal readonly record struct WeightComparison(DatedReading From, DatedReading To)
{
    internal static WeightComparison Between(DatedReading a, DatedReading b) => a.Day <= b.Day ? new(a, b) : new(b, a);
    internal bool Single => From.Day == To.Day;
    internal double Change => To.Value - From.Value;
    internal double Percentage => Change / From.Value * 100;
    internal string ChangeText(WeightUnit unit) => $"{Signed(Change)} {WeightCheckIn.Symbol(unit)}";
    internal string PercentageText => double.IsFinite(Percentage) ? Signed(Percentage) + "%" : "—";

    private static string Signed(double amount) => Math.Round(amount, 2) == 0 ? "0" : amount.ToString("+0.##;−0.##;0");

    internal static int Nearest(IReadOnlyList<DatedReading> points, double dayNumber)
    {
        int nearest = -1;
        double best = double.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            double distance = Math.Abs(dayNumber - points[i].Day.DayNumber);
            if (distance < best)
            {
                best = distance;
                nearest = i;
            }
        }
        return nearest;
    }
}
