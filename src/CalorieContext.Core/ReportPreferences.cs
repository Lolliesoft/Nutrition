using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record PersonalGoal(
    [property: JsonRequired] int Field,
    [property: JsonRequired] double Amount,
    [property: JsonRequired] bool Maximum)
{
    [JsonIgnore] public NutritionField Nutrient => NutritionField.Food[Field];
    public bool Met(double value) => Maximum ? value <= Amount : value >= Amount;
    [JsonIgnore] public string Label => (Maximum ? "Limit" : "Goal") + $" · {Amount:G} {Nutrient.Unit}";
}

public sealed record PortionFix(
    [property: JsonRequired] string Food,
    [property: JsonRequired] string Unit,
    [property: JsonRequired] double Quantity,
    [property: JsonRequired] int Field,
    [property: JsonRequired] double?[] Before,
    [property: JsonRequired] double Amount)
{
    [JsonIgnore] public string Portion => Unit is "g" or "mL" or "oz" ? $"{Quantity:G} {Unit}" :
        Quantity == 1 ? Unit : $"{Quantity:G} × {Unit}";
    [JsonIgnore] public string Description => $"{Food} · {Portion}\n{NutritionField.Food[Field].Name} · " +
        $"{(Before[Field] is double old ? old.ToString("G") : "Missing")} → {Amount:G} {NutritionField.Food[Field].Unit}";

    public bool SameSource(string name, string unit, double quantity, double?[] values) =>
        Food == name && Unit == unit && Quantity == quantity && Before.SequenceEqual(values);

    public bool SameSlot(PortionFix other) => Field == other.Field &&
        SameSource(other.Food, other.Unit, other.Quantity, other.Before);

    public static double?[] Values(DiaryTransferNutrition n) => [
        n.Calories, n.Protein, n.Carbs, n.Fat, n.Sodium,
        n.SaturatedFat, n.Cholesterol, n.Fiber, n.TotalSugars, n.AddedSugars,
        n.Additional.TransFat, n.Calcium, n.Potassium, n.Phosphorus, n.Additional.Iron,
        n.Additional.Magnesium, n.Additional.Zinc, n.Additional.Selenium, n.Additional.VitaminD, n.Additional.VitaminC,
        n.Additional.VitaminB12, n.Additional.TotalFolate, n.Additional.Copper, n.Additional.Manganese
    ];

    public DiaryTransferNutrition Apply(DiaryTransferNutrition n)
    {
        var changed = Field switch
        {
            0 => n with { Calories = Amount },
            1 => n with { Protein = Amount },
            2 => n with { Carbs = Amount },
            3 => n with { Fat = Amount },
            4 => n with { Sodium = Amount },
            5 => n with { SaturatedFat = Amount },
            6 => n with { Cholesterol = Amount },
            7 => n with { Fiber = Amount },
            8 => n with { TotalSugars = Amount },
            9 => n with { AddedSugars = Amount },
            10 => n with { Additional = n.Additional with { TransFat = Amount } },
            11 => n with { Calcium = Amount },
            12 => n with { Potassium = Amount },
            13 => n with { Phosphorus = Amount },
            14 => n with { Additional = n.Additional with { Iron = Amount } },
            15 => n with { Additional = n.Additional with { Magnesium = Amount } },
            16 => n with { Additional = n.Additional with { Zinc = Amount } },
            17 => n with { Additional = n.Additional with { Selenium = Amount } },
            18 => n with { Additional = n.Additional with { VitaminD = Amount } },
            19 => n with { Additional = n.Additional with { VitaminC = Amount } },
            20 => n with { Additional = n.Additional with { VitaminB12 = Amount } },
            21 => n with { Additional = n.Additional with { TotalFolate = Amount } },
            22 => n with { Additional = n.Additional with { Copper = Amount } },
            23 => n with { Additional = n.Additional with { Manganese = Amount } },
            _ => throw new InvalidDataException("Choose a valid nutrient.")
        };
        return changed with { Additional = changed.Additional with
            { Corrections = changed.Additional.Corrections | NutritionField.Food[Field].Flag } };
    }
}

// A separate opt-in exchange keeps names from remembered corrections out of basic target transfers.
public sealed record ReportPreferences(
    [property: JsonRequired] PersonalGoal[] Goals,
    [property: JsonRequired] PortionFix[] Saved,
    [property: JsonRequired] int View,
    [property: JsonRequired] int Measure)
{
    public const int MaximumSaved = 500;
    public const string Extension = ".ccreports";
    public static readonly string[] Sections = ["Averages", "Meal plans", "Targets", "Daily detail", "Nutrients",
        "Missing data", "Quality", "Top foods", "Trends", "Daily goals", "Consistency", "Food ideas"];
    public static ReportPreferences Empty => new([], [], 0, -1);
    public const string Invalid = "These report preferences are incomplete or invalid.";
    public void Validate()
    {
        if (View < 0 || View >= Sections.Length || Measure is < -1 or > 23 ||
            Goals is null || Goals.Length > 20 || Saved is null || Saved.Length > MaximumSaved)
            throw new InvalidDataException(Invalid);
        var fields = new HashSet<int>();
        foreach (var g in Goals)
            if (g == null || g.Field is < 4 or > 23 || !fields.Add(g.Field) || !double.IsFinite(g.Amount) ||
                g.Amount <= 0 || g.Amount > 999999999) throw new InvalidDataException(Invalid);
        for (int i = 0; i < Saved.Length; i++)
        {
            var item = Saved[i];
            if (item == null || string.IsNullOrWhiteSpace(item.Food) || item.Food.Length > 8192 ||
                string.IsNullOrWhiteSpace(item.Unit) || item.Unit.Length > 8192 || item.Unit == "Logged portion" ||
                !double.IsFinite(item.Quantity) || item.Quantity <= 0 || item.Field is < 0 or > 23 ||
                item.Before is not { Length: 24 } || item.Before.Any(x => x != null && !double.IsFinite(x.Value)) ||
                !double.IsFinite(item.Amount) || item.Amount is < 0 or > 999999999 || item.Before[item.Field] == item.Amount ||
                Saved.Take(i).Any(item.SameSlot)) throw new InvalidDataException(Invalid);
        }
    }

    public PortionFix[] Offers(string name, string unit, double quantity, DiaryTransferNutrition nutrition)
    {
        if (Saved.Length == 0) return [];
        var amounts = PortionFix.Values(nutrition);
        return Saved.Where(x => (nutrition.Additional.Corrections & (1 << x.Field)) == 0 &&
            x.SameSource(name, unit, quantity, amounts)).ToArray();
    }

    public ReportPreferences WithoutGoal(int field) => this with { Goals = Goals.Where(x => x.Field != field).ToArray() };

    public ReportPreferences WithGoal(int field, string? text, bool maximum)
    {
        const System.Globalization.NumberStyles style = System.Globalization.NumberStyles.AllowDecimalPoint;
        if (field is < 4 or > 23 || !(double.TryParse(text?.Trim(), style, System.Globalization.CultureInfo.CurrentCulture, out double amount)
            || double.TryParse(text?.Trim(), style, System.Globalization.CultureInfo.InvariantCulture, out amount)) ||
            !double.IsFinite(amount) || amount <= 0 || amount > 999999999)
            throw new ArgumentException("Enter a daily amount above zero and up to 999999999 without thousands separators.");
        return this with { Goals = WithoutGoal(field).Goals.Append(new PersonalGoal(field, amount, maximum)).OrderBy(x => x.Field).ToArray() };
    }

    public string Summary() => $"{Goals.Length} daily targets · {Saved.Length} saved corrections\n" +
        $"Last report · {Sections[View]}" + (Measure < 0 ? "" : $" · {NutritionField.Food[Measure].Name}");
    public string Describe() => Summary() + "\n\n" +
        string.Join("\n", Goals.Select(g => $"{g.Nutrient.Name} · {g.Label}")) +
        string.Join("", Saved.Select(f => "\n\n" + f.Description));

    public void Export(Stream output, DiaryTransferSource source, string passphrase)
    {
        Validate();
        var today = DateOnly.FromDateTime(DateTime.Today);
        EncryptedDiaryFile.Write(output, new AndroidDiaryFile(today, today, []) { Reports = this }, source, passphrase);
    }

    public static ReportPreferences Import(Stream input, DiaryTransferSource source, string passphrase) =>
        EncryptedDiaryFile.Read(input, source, passphrase).Reports ??
        throw new InvalidDataException("Choose the encrypted .ccreports file created under Reports.");
}
