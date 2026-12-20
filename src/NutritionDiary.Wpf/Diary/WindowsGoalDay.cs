using CalorieContext.Core;

namespace NutritionDiary.Wpf;

internal sealed record WindowsGoalDay(string Date, NutrientBalance[] Totals)
{
    internal static double?[] Values(Nutrients value) => PortionFix.Values(AndroidDiaryImport.Snapshot(value));

    internal static WindowsGoalDay Create(string date, PersonalGoal[] goals, IEnumerable<DiaryEntry> foods)
    {
        if (goals.Length == 0) return new(date, []);
        var portions = foods.Select(f => Values(f.Nutrition)).ToArray();
        return new(date, goals.Select(g => NutrientBalance.From(g.Nutrient, g,
            portions.Select(p => p[g.Field]))).ToArray());
    }

    internal string Preview(Nutrients portion)
    {
        var values = Values(portion);
        return string.Join("\n", Totals.Select(b =>
        {
            var impact = new PortionImpact(b, values[b.Field.Index]);
            return $"{impact.Change} → {impact.Result} ({b.Target!.Label})";
        }));
    }

    internal IEnumerable<FoodComparisonRow> Compare(Nutrients? first, Nutrients? second)
    {
        var left = first == null ? null : Values(first);
        var right = second == null ? null : Values(second);
        foreach (var b in Totals)
        {
            string Result(double?[]? values)
            {
                if (values == null) return "—";
                var total = b.Add(values[b.Field.Index]);
                return total.Complete ? total.Reading + "\n" + total.Status : "Incomplete";
            }
            yield return new($"{b.Field.Name}\nDay total", Result(left), Result(right), b.Target!.Label);
        }
    }
}
