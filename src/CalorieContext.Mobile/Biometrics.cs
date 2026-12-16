using System.Globalization;

namespace CalorieContext.Mobile;

// Stored codes are stable. Weight is a view of the existing check-ins, never a second weight log.
internal enum BioMetric { Pressure = 1, HeartRate = 2, Glucose = 3, Weight = 4, Waist = 5, BodyFat = 6, Sleep = 7, Energy = 8, Mood = 9 }

internal sealed record Measurement(BioMetric Metric, string Name, string[] Units, string[] Contexts)
{
    internal static readonly Measurement[] All =
    [
        new(BioMetric.Pressure, "Blood pressure", ["mmHg"], ["Seated", "Standing", "Lying down"]),
        new(BioMetric.HeartRate, "Heart rate", ["bpm"], ["Resting", "Active", "After exercise"]),
        new(BioMetric.Glucose, "Blood glucose", ["mg/dL", "mmol/L"], ["Fasting", "Before meal", "After meal", "Bedtime"]),
        new(BioMetric.Weight, "Weight", ["lb", "kg"], []),
        new(BioMetric.Waist, "Waist", ["in", "cm"], []),
        new(BioMetric.BodyFat, "Body fat", ["%"], []),
        new(BioMetric.Sleep, "Sleep", ["h"], []),
        new(BioMetric.Energy, "Energy", ["/5"], []),
        new(BioMetric.Mood, "Mood", ["/5"], [])
    ];

    internal static Measurement For(BioMetric metric) => All.First(m => m.Metric == metric);
    internal static BioMetric[] Defaults => [BioMetric.Pressure, BioMetric.HeartRate, BioMetric.Glucose];
    internal static bool ValidPins(IReadOnlyList<BioMetric> pins) =>
        pins.Count == 3 && pins.Distinct().Count() == 3 && pins.All(m => Enum.IsDefined(m));
    internal string Prompt => Metric switch
    {
        BioMetric.Pressure => "Systolic",
        BioMetric.Sleep => "Hours slept",
        BioMetric.Mood or BioMetric.Energy => "Rating (1 low to 5 high)",
        _ => Name
    };
}

internal sealed record BiometricReading(long Id, BioMetric Metric, DateOnly Day, int Minute, double Value,
    string Unit, double? Diastolic = null, double? Pulse = null, string Context = "", string Note = "")
{
    internal const int MaxNotes = 500;
    internal string Time => Metric == BioMetric.Weight ? "Check-in" : new TimeOnly(Minute / 60, Minute % 60).ToString("t");
    internal string Amount => Diastolic is double lower ? $"{Value:0}/{lower:0}" : $"{Value:0.##}";
    internal string Description => string.Join(" · ", new[] { Time, Context, Pulse.HasValue ? $"Pulse {Pulse:0} bpm" : null }
        .Where(s => !string.IsNullOrEmpty(s)));

    internal static bool TryNumber(string? text, out double number)
    {
        var input = text?.Trim();
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        return (double.TryParse(input, style, CultureInfo.CurrentCulture, out number)
                || double.TryParse(input, style, CultureInfo.InvariantCulture, out number))
            && double.IsFinite(number) && number == Math.Round(number, 2);
    }

    internal string? ValidationError()
    {
        if (Id < 0 || !Enum.IsDefined(Metric) || Metric == BioMetric.Weight || Minute is < 0 or >= 1440)
            return "Choose a measurement and time.";
        var type = Measurement.For(Metric);
        if (!type.Units.Contains(Unit) || Context != "" && !type.Contexts.Contains(Context))
            return "Check the unit and reading context.";
        if (Note is null || Note.Length > MaxNotes || Note.Contains('\0')) return "Check the note.";
        if (!double.IsFinite(Value) || Value < 0 || Value > 99999 || Value != Math.Round(Value, 2)
            || Value == 0 && Metric != BioMetric.Sleep)
            return "Enter a positive value with up to two decimal places.";
        if (Metric != BioMetric.Pressure && (Diastolic.HasValue || Pulse.HasValue))
            return "Only blood pressure has a second value and pulse.";
        static bool Whole(double value) => value is >= 1 and <= 999 && value == Math.Truncate(value);
        return Metric switch
        {
            BioMetric.Pressure when !Whole(Value) || Diastolic is not double lower || !Whole(lower) || lower >= Value
                => "Enter both whole numbers, with systolic above diastolic.",
            BioMetric.Pressure when Pulse is double pulse && !Whole(pulse) => "Enter a whole number for pulse or leave it blank.",
            BioMetric.HeartRate when !Whole(Value) => "Enter heart rate in whole beats per minute.",
            BioMetric.BodyFat when Value > 100 => "Enter a percentage up to 100.",
            BioMetric.Sleep when Value > 24 => "Enter up to 24 hours.",
            BioMetric.Energy or BioMetric.Mood when Value > 5 || Value != Math.Truncate(Value) => "Choose a whole number from 1 to 5.",
            _ => null
        };
    }
}

internal sealed record BiometricHistory(DateOnly First, DateOnly Last, BioMetric[] Pins, BiometricReading[] Readings)
{
    internal BiometricReading[] For(BioMetric metric) => Readings.Where(r => r.Metric == metric)
        .OrderByDescending(r => r.Day).ThenByDescending(r => r.Minute).ThenByDescending(r => r.Id).ToArray();

    // Preserve the units as entered. Different glucose or waist units never share an axis.
    internal BiometricReading[] Daily(BioMetric metric, string unit) =>
        For(metric).Where(r => r.Unit == unit).DistinctBy(r => r.Day).Reverse().ToArray();

    internal static DateOnly Start(DateOnly end, int days) =>
        DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - days + 1));
}
