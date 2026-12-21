using System.Globalization;

namespace CalorieContext.Mobile;

internal readonly record struct MacroSplit(int Protein, int Carbs)
{
    internal int Fat => 100 - Protein - Carbs;
    internal bool IsValid => Protein is >= 1 and <= 98 && Carbs is >= 1 and <= 98 && Fat > 0;
    internal int Code => Protein * 100 + Carbs;
    internal string Summary => $"{Protein}% protein · {Carbs}% carbs · {Fat}% fat";

    internal static MacroSplit FromGrams(DiaryTargets targets)
    {
        if (targets is { Protein: double p, Carbs: double c, Fat: double f })
        {
            double total = p * 4 + c * 4 + f * 9;
            if (!double.IsFinite(total) || total <= 0) return new(20, 50);
            int protein = Math.Clamp((int)Math.Round(p * 400 / total), 1, 98);
            return new(protein, Math.Clamp((int)Math.Round(c * 400 / total), 1, 99 - protein));
        }
        return new(20, 50);
    }

    // Reserve at least one percentage point for each other nutrient.
    internal MacroSplit Move(int index, int value)
    {
        int part = Math.Clamp(value, 1, 98);
        int keepProtein = Math.Min(Protein, 99 - part);
        return index switch
        {
            0 => new(part, Math.Max(1, 100 - Fat - part)),
            1 => new(keepProtein, part),
            2 => new(keepProtein, 100 - part - keepProtein),
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    internal DiaryTargets? Calculate(double? calories)
    {
        if (!IsValid || calories is not double kcal || !double.IsFinite(kcal) || kcal <= 0) return null;
        double Grams(int percent, int factor) => Math.Round(kcal / 100 * percent / factor, 1, MidpointRounding.AwayFromZero);
        var result = new DiaryTargets(kcal, Grams(Protein, 4), Grams(Carbs, 4), Grams(Fat, 9));
        return result is { Protein: > 0, Carbs: > 0, Fat: > 0 } ? result : null;
    }
}

// Stored by number. Diary amounts, goals and transfers remain integer millilitres.
internal enum WaterUnit { Millilitres, Litres, FluidOunces, Cups }

internal static class WaterMeasure
{
    internal static int QuickAmount(this WaterUnit unit) => unit is WaterUnit.FluidOunces or WaterUnit.Cups ? 237 : 250;

    internal static readonly string[] Names = ["Millilitres (mL)", "Litres (L)", "US fluid ounces", "US cups"];
    internal static string Symbol(this WaterUnit unit) => unit switch
    {
        WaterUnit.Litres => "L", WaterUnit.FluidOunces => "fl oz", WaterUnit.Cups => "cups", _ => "mL"
    };

    internal static decimal Factor(this WaterUnit unit) => unit switch
    {
        WaterUnit.Millilitres => 1m, WaterUnit.Litres => 1000m,
        WaterUnit.FluidOunces => 29.5735295625m, WaterUnit.Cups => 236.5882365m,
        _ => throw new ArgumentOutOfRangeException(nameof(unit))
    };

    internal static string Input(this WaterUnit unit, long ml)
    {
        // Use the shortest editable value that round-trips to the same mL.
        // For example a stored 237 mL reopens as 1 cup or 8 fl oz.
        decimal factor = unit.Factor();
        decimal exact = ml / factor;
        for (int digits = 0; digits < 3; digits++)
        {
            decimal candidate = decimal.Round(exact, digits, MidpointRounding.AwayFromZero);
            if (decimal.Round(candidate * factor, 0, MidpointRounding.AwayFromZero) == ml)
                return candidate.ToString("0.##", CultureInfo.CurrentCulture);
        }
        return exact.ToString("0.###", CultureInfo.CurrentCulture);
    }
    internal static string DisplayNumber(this WaterUnit unit, long ml)
    {
        if (unit == WaterUnit.Millilitres) return ml.ToString("N0");
        var amount = ml / unit.Factor();
        if (unit == WaterUnit.FluidOunces && ml > 0 && Math.Round(Math.Round(amount) * unit.Factor()) == ml)
            return Math.Round(amount).ToString(CultureInfo.CurrentCulture);
        return amount is > 0 and < 0.005m && unit != WaterUnit.Litres ? $"<{0.01:0.00}" :
            amount.ToString(unit == WaterUnit.Litres ? "0.###" : "0.##", CultureInfo.CurrentCulture);
    }
    internal static string Format(this WaterUnit unit, long ml)
    {
        string number = unit.DisplayNumber(ml);
        return $"{number} {(unit == WaterUnit.Cups && number == "1" ? "cup" : unit.Symbol())}";
    }

    internal static bool TryRead(this WaterUnit unit, string? input, long max, out long ml)
    {
        ml = 0;
        if (!decimal.TryParse(input?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var number)
            || number <= 0 || number > max || (unit == WaterUnit.Millilitres && decimal.Truncate(number) != number)) return false;
        decimal rounded = decimal.Round(number * unit.Factor(), 0, MidpointRounding.AwayFromZero);
        if (rounded < 1 || rounded > max) return false;
        ml = (long)rounded;
        return true;
    }
}
