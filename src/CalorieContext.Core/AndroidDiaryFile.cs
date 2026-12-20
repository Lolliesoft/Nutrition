using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record AndroidDiaryFile(DateOnly Start, DateOnly End, AndroidDiaryFood[] Entries)
{
    internal const string FileKind = "CalorieContext.AndroidDiary";
    private const int FoodOnlyVersion = 1;
    private const int WaterVersion = 2;
    private const int NotesVersion = 3;
    private const int WeightsVersion = 4;
    private const int ActivitiesVersion = 5;
    private const int TargetsVersion = 6;
    private const int CustomFoodsVersion = 7;
    private const int SavedMealsVersion = 8;
    private const int MealDraftVersion = 9;
    private const int CalendarVersion = 10;
    // Older readers must explicitly decline transfers with nutrients they would silently lose.
    private const int ExtendedNutritionVersion = 11;
    private bool HasExtendedNutrition =>
        Entries.Any(e => e.Nutrition.Additional.Extended) ||
        CustomFoods.Any(x => x.Food.Nutrition.Additional.Extended) ||
        SavedMeals.Any(x => x.Meal.Foods.Any(f => f.Nutrition.Additional.Extended)) ||
        MealDrafts.Any(x => x.Draft.Foods.Any(f => f.Food.Nutrition.Additional.Extended));
    private const long MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxEntries = 100_000;

    public DiaryTransferWater[] Water { get; init; } = [];
    public DiaryTransferNote[] Notes { get; init; } = [];
    public DiaryTransferWeight[] Weights { get; init; } = [];
    public DiaryTransferActivity[] Activities { get; init; } = [];
    public DiaryTransferTargets? Targets { get; init; }
    public CustomFoodTransfer[] CustomFoods { get; init; } = [];
    public SavedMealTransfer[] SavedMeals { get; init; } = [];
    public MealDraftTransfer[] MealDrafts { get; init; } = [];
    public ScheduledTarget[] Calendar { get; init; } = [];
    private const int ReportPreferencesVersion = 12;
    public ReportPreferences? Reports { get; init; }
    public bool HasDiaryContents => Entries.Length > 0 || Water.Length > 0 || Notes.Length > 0 || Weights.Length > 0 || Activities.Length > 0;
    public bool HasContents => HasDiaryContents || Targets is not null || CustomFoods.Length > 0 || SavedMeals.Length > 0 || MealDrafts.Length > 0 || Calendar.Length > 0;

    public void Write(Stream output)
    {
        Validate();
        int version = Reports != null ? ReportPreferencesVersion : HasExtendedNutrition ? ExtendedNutritionVersion : Calendar.Length > 0 ? CalendarVersion : MealDrafts.Length > 0 ? MealDraftVersion : SavedMeals.Length > 0 ? SavedMealsVersion
            : CustomFoods.Length > 0 ? CustomFoodsVersion : Targets is not null ? TargetsVersion
            : Activities.Length > 0 ? ActivitiesVersion : Weights.Length > 0 ? WeightsVersion
            : Notes.Length > 0 ? NotesVersion : Water.Length > 0 ? WaterVersion : FoodOnlyVersion;
        JsonSerializer.Serialize(output, new AndroidDiaryDocument(FileKind, version, Start, End, Entries,
                Water.Length == 0 ? null : Water, Notes.Length == 0 ? null : Notes, Weights.Length == 0 ? null : Weights,
                Activities.Length == 0 ? null : Activities, Targets, CustomFoods.Length == 0 ? null : CustomFoods,
                SavedMeals.Length == 0 ? null : SavedMeals, MealDrafts.Length == 0 ? null : MealDrafts,
                Calendar.Length == 0 ? null : Calendar, Reports),
            AndroidDiaryJsonContext.Default.AndroidDiaryDocument);
        if (output.CanSeek && output.Length > MaxFileBytes)
            throw new InvalidDataException("This diary export is too large. Choose a shorter date range.");
    }

    public static AndroidDiaryFile Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 1 or > MaxFileBytes)
            throw new InvalidDataException("Choose a diary file of up to 64 MB exported by CalorieContext for Android.");

        return ReadContents(input);
    }

    internal static AndroidDiaryFile ReadContents(Stream input)
    {
        AndroidDiaryDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(input, AndroidDiaryJsonContext.Default.AndroidDiaryDocument);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The diary file is incomplete or unreadable.", error);
        }
        if (document?.Kind != FileKind)
            throw new InvalidDataException("On Android, use Export diary to Windows to create the diary file.");
        if (document.Version is < FoodOnlyVersion or > ReportPreferencesVersion)
            throw new InvalidDataException("This diary file requires a newer version of CalorieContext.");
        if (document.Version == FoodOnlyVersion && document.Water is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid water section.");
        if (document.Version < NotesVersion && document.Notes is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid notes section.");
        if (document.Version < WeightsVersion && document.Weights is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid weight section.");
        if (document.Version < ActivitiesVersion && document.Activities is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid activity section.");
        if (document.Version < TargetsVersion && document.Targets is not null)
            throw new InvalidDataException("This diary file has an invalid daily targets section.");
        if (document.Version < CustomFoodsVersion && document.CustomFoods is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid custom foods section.");
        if (document.Version < SavedMealsVersion && document.SavedMeals is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid saved meals section.");
        if (document.Version < MealDraftVersion && document.MealDrafts is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid Meal Planner section.");

        if (document.Version < CalendarVersion && document.Calendar is not null ||
            document.Version == CalendarVersion && document.Calendar is not { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid target calendar.");

        var file = new AndroidDiaryFile(document.Start, document.End, document.Entries)
        {
            Water = document.Water ?? [],
            Notes = document.Notes ?? [],
            Weights = document.Weights ?? [],
            Activities = document.Activities ?? [],
            Targets = document.Targets,
            CustomFoods = document.CustomFoods ?? [],
            SavedMeals = document.SavedMeals ?? [],
            MealDrafts = document.MealDrafts ?? [],
            Reports = document.Reports,
            Calendar = document.Calendar ?? []
        };
        file.Validate();
        if ((file.Reports != null) != (document.Version == ReportPreferencesVersion))
            throw new InvalidDataException(ReportPreferences.Invalid);
        if (file.HasExtendedNutrition != (document.Version == ExtendedNutritionVersion))
            throw new InvalidDataException("The diary file has an invalid nutrient section.");
        return file;
    }

    private void Validate()
    {
        if (Start > End || Entries is null)
            throw new InvalidDataException("The Android diary file has an invalid date range or is missing its food entries.");
        if (Entries.Length > MaxEntries)
            throw new InvalidDataException("This file has too many diary entries. Choose a shorter date range.");

        if (Reports != null)
        {
            Reports.Validate();
            if (HasContents) throw new InvalidDataException(ReportPreferences.Invalid);
        }
        ScheduledTarget.Validate(Calendar, Start, End);
        var ids = new HashSet<Guid>();
        foreach (var entry in Entries)
        {
            if (entry is null || entry.Id == Guid.Empty || !ids.Add(entry.Id) || entry.Day < Start || entry.Day > End ||
                !ValidText(entry.Meal) || !ValidText(entry.Name) || !ValidText(entry.Serving) ||
                !double.IsFinite(entry.Quantity) || entry.Quantity <= 0 || entry.Nutrition is null || !entry.Nutrition.IsFinite ||
                (entry.WindowsOrigin is string origin && !IsWindowsFingerprint(origin)))
            throw new InvalidDataException("The diary file contains an invalid or repeated food entry.");
        }

        if (Water is null || Water.Length > MaxEntries)
            throw new InvalidDataException("The diary file contains too many water totals.");
        var waterDays = new HashSet<DateOnly>();
        foreach (var water in Water)
            if (water.Day < Start || water.Day > End || !waterDays.Add(water.Day) ||
                !WaterDiaryTransfer.IsValidTotal(water.Millilitres))
                throw new InvalidDataException("The diary file contains an invalid or repeated daily water total.");

        if (Notes is null || Notes.Length > MaxEntries)
            throw new InvalidDataException("The diary file contains too many diary notes.");
        var noteDays = new HashSet<DateOnly>();
        foreach (var note in Notes)
            if (note.Day < Start || note.Day > End || !noteDays.Add(note.Day) ||
                note.Text is null || note.Text.Length > DiaryNoteTransfer.MaxLength)
                throw new InvalidDataException("The diary file contains an invalid or repeated diary note.");

        if (Weights is null || Weights.Length > MaxEntries)
            throw new InvalidDataException("The diary file contains too many weight check-ins.");
        var weightDays = new HashSet<DateOnly>();
        foreach (var weight in Weights)
            if (weight.Day < Start || weight.Day > End || !weightDays.Add(weight.Day) ||
                weight.Value is DiaryWeight entry && !WeightDiaryTransfer.IsValidAmount(entry.Amount, entry.Unit))
                throw new InvalidDataException("The diary file contains an invalid or repeated weight check-in.");

        if (Activities is null || Activities.Length > MaxEntries)
            throw new InvalidDataException("The diary file contains too many activity records.");
        var activityIds = new HashSet<Guid>();
        foreach (var activity in Activities)
            if (activity is null || activity.Day < Start || activity.Day > End || activity.Id == Guid.Empty || !activityIds.Add(activity.Id) ||
                activity.Value is { } entry && !ActivityDiaryTransfer.IsValid(entry))
                throw new InvalidDataException("The diary file contains an invalid or repeated activity record.");

        if (Targets is { } targets && DiaryTargetTransfer.Kinds.Any(kind => !DiaryTargetTransfer.IsValidAmount(targets.Amount(kind))))
            throw new InvalidDataException("The diary file contains an invalid daily target.");

        if (CustomFoods is null || CustomFoods.Length > MaxEntries)
            throw new InvalidDataException("This file contains too many custom foods.");
        var customIds = new HashSet<Guid>();
        foreach (var food in CustomFoods)
            if (food is null || !food.IsValid || !customIds.Add(food.Id))
                throw new InvalidDataException("This file contains an invalid or repeated custom food.");

        if (SavedMeals is null || SavedMeals.Length > MaxEntries)
            throw new InvalidDataException("This file contains too many saved meals.");
        var mealIds = new HashSet<Guid>();
        int remainingFoods = MaxEntries;
        foreach (var meal in SavedMeals)
        {
            if (meal is null || !meal.IsValid || !mealIds.Add(meal.Id))
                throw new InvalidDataException("This file contains an invalid or repeated saved meal.");
            if (meal.Meal.Foods.Length > remainingFoods)
                throw new InvalidDataException("This file contains too many foods in saved meals.");
            remainingFoods -= meal.Meal.Foods.Length;
        }

        if (MealDrafts is null || MealDrafts.Length > MaxEntries)
            throw new InvalidDataException("This file contains too many Meal Planner dates.");
        var plannedDays = new HashSet<DateOnly>();
        remainingFoods = MaxEntries;
        foreach (var transfer in MealDrafts)
        {
            if (transfer is not { Revision: var revision, Draft: { Foods: not null } draft } || revision == Guid.Empty ||
                draft.Day < Start || draft.Day > End || !plannedDays.Add(draft.Day) ||
                draft.Foods.Length > remainingFoods || draft.Foods.Any(food => food is not { IsValid: true }))
                throw new InvalidDataException("This file contains an invalid or repeated Meal Planner draft.");
            remainingFoods -= draft.Foods.Length;
        }
    }

    private static bool ValidText(string? text) => text is { Length: <= 8192 } && !string.IsNullOrWhiteSpace(text);

    public string DescribeContents()
    {
        var parts = new List<string>(9);
        if (Entries.Length > 0)
            parts.Add($"{Entries.Length:N0} food {(Entries.Length == 1 ? "entry" : "entries")}");
        if (Water.Length > 0)
            parts.Add($"water for {Water.Length:N0} {(Water.Length == 1 ? "day" : "days")}");
        if (Notes.Length > 0)
            parts.Add($"{Notes.Length:N0} diary note {(Notes.Length == 1 ? "record" : "records")}");
        if (Weights.Length > 0)
            parts.Add($"{Weights.Length:N0} weight {(Weights.Length == 1 ? "record" : "records")}");
        if (Activities.Length > 0)
            parts.Add($"{Activities.Length:N0} activity {(Activities.Length == 1 ? "record" : "records")}");
        if (Targets is not null)
            parts.Add("daily targets");
        if (CustomFoods.Length > 0)
            parts.Add($"{CustomFoods.Length:N0} custom {(CustomFoods.Length == 1 ? "food" : "foods")}");
        if (SavedMeals.Length > 0)
            parts.Add($"{SavedMeals.Length:N0} saved {(SavedMeals.Length == 1 ? "meal" : "meals")}");
        if (MealDrafts.Length > 0)
            parts.Add($"{MealDrafts.Length:N0} Meal Planner {(MealDrafts.Length == 1 ? "update" : "updates")}");
        int templates = Calendar.Count(item => item.Template != null);
        if (templates > 0) parts.Add($"{templates:N0} target template{(templates == 1 ? "" : "s")}");
        if (Calendar.Length > templates) parts.Add($"{Calendar.Count(t => t.Week)} target weeks and {Calendar.Count(t => t.Start != null && !t.Week)} custom days");
        return parts.Count switch
        {
            0 => "an empty diary",
            1 => parts[0],
            2 => $"{parts[0]} and {parts[1]}",
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))}, and {parts[^1]}"
        };
    }

    public static bool IsWindowsFingerprint(string text) => text.Length == 64 && text.All(char.IsAsciiHexDigit);
}

public sealed record AndroidDiaryFood(Guid Id, DateOnly Day, string Meal, string Name, string Serving, double Quantity,
    DiaryTransferNutrition Nutrition, string? WindowsOrigin = null)
{
    public DiaryEntryKey MatchKey => new(Day, Meal, Name, Serving, Quantity,
        Nutrition.Calories, Nutrition.Protein, Nutrition.Carbs, Nutrition.Fat);

    public string SnapshotFingerprint() => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this, AndroidDiaryJsonContext.Default.AndroidDiaryFood)));
}

public sealed record DiaryTransferNutrition(double? Calories, double? Protein, double? Carbs, double? Fat,
    double? Fiber, double? SaturatedFat, double? Cholesterol, double? Sodium, double? TotalSugars, double? Calcium,
    double? AddedSugars, double? Potassium, double? Phosphorus, AdditionalDiaryNutrients Additional)
{
    internal static readonly (string Label, string Unit, Func<DiaryTransferNutrition, double?> Read)[] Fields =
    [
        ("Calories", "kcal", n => n.Calories), ("Protein", "g", n => n.Protein),
        ("Carbs", "g", n => n.Carbs), ("Total fat", "g", n => n.Fat),
        ("Saturated fat", "g", n => n.SaturatedFat), ("Trans fat", "g", n => n.Additional.TransFat),
        ("Cholesterol", "mg", n => n.Cholesterol), ("Sodium", "mg", n => n.Sodium),
        ("Fiber", "g", n => n.Fiber), ("Total sugars", "g", n => n.TotalSugars),
        ("Added sugars", "g", n => n.AddedSugars), ("Vitamin D", "mcg", n => n.Additional.VitaminD),
        ("Calcium", "mg", n => n.Calcium), ("Iron", "mg", n => n.Additional.Iron),
        ("Potassium", "mg", n => n.Potassium), ("Phosphorus", "mg", n => n.Phosphorus),
        ("Magnesium", "mg", n => n.Additional.Magnesium), ("Zinc", "mg", n => n.Additional.Zinc),
        ("Selenium", "mcg", n => n.Additional.Selenium),
        ("Vitamin C", "mg", n => n.Additional.VitaminC),
        ("Vitamin B12", "mcg", n => n.Additional.VitaminB12),
        ("Total folate", "mcg", n => n.Additional.TotalFolate),
        ("Copper", "mg", n => n.Additional.Copper),
        ("Manganese", "mg", n => n.Additional.Manganese)
    ];

    internal static string DisplayAmount(double? amount, string unit) => amount is double value ? $"{value:G} {unit}" : "—";

    internal bool IsFinite => Additional.IsFinite && new[] { Calories, Protein, Carbs, Fat, Fiber, SaturatedFat,
        Cholesterol, Sodium, TotalSugars, Calcium, AddedSugars, Potassium, Phosphorus }
        .All(amount => amount is null || double.IsFinite(amount.Value));
}

public readonly record struct AdditionalDiaryNutrients(double? TransFat, double? VitaminD, double? Iron,
    double? Magnesium, double? Zinc, double? Selenium)
{
    public double? VitaminC { get; init; }
    public double? VitaminB12 { get; init; }
    public double? TotalFolate { get; init; }
    public double? Copper { get; init; }
    public double? Manganese { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Corrections { get; init; }
    internal bool Extended => Corrections != 0 || VitaminC.HasValue || VitaminB12.HasValue ||
        TotalFolate.HasValue || Copper.HasValue || Manganese.HasValue;

    public AdditionalDiaryNutrients Scale(double factor) => new(TransFat * factor, VitaminD * factor, Iron * factor,
        Magnesium * factor, Zinc * factor, Selenium * factor)
    {
        VitaminC = VitaminC * factor, VitaminB12 = VitaminB12 * factor, TotalFolate = TotalFolate * factor,
        Copper = Copper * factor, Manganese = Manganese * factor, Corrections = Corrections
    };

    public bool IsFinite => Corrections is >= 0 and <= 0xFFFFFF &&
        new[] { VitaminC, VitaminB12, TotalFolate, Copper, Manganese }.All(n => n is null or >= 0 && (n == null || double.IsFinite(n.Value))) &&
        new[] { TransFat, VitaminD, Iron, Magnesium, Zinc, Selenium }
        .All(amount => amount is null || double.IsFinite(amount.Value));
}

public readonly record struct DiaryEntryKey(DateOnly Day, string Meal, string Name, string Serving, double Quantity,
    double? Calories, double? Protein, double? Carbs, double? Fat)
{
    // This is also the identity used by earlier Android releases when importing a Windows backup.
    public string WindowsFingerprint(long id)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(id);
            writer.Write(Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            writer.Write(Meal);
            writer.Write(Name);
            writer.Write(Serving);
            writer.Write(Quantity);
            WriteAmount(Calories);
            WriteAmount(Protein);
            WriteAmount(Carbs);
            WriteAmount(Fat);

            void WriteAmount(double? value)
            {
                writer.Write(value.HasValue);
                if (value is double amount)
                    writer.Write(amount);
            }
        }
        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }
}

internal sealed record AndroidDiaryDocument(
    [property: JsonRequired] string Kind, [property: JsonRequired] int Version,
    [property: JsonRequired] DateOnly Start, [property: JsonRequired] DateOnly End,
    [property: JsonRequired] AndroidDiaryFood[] Entries, DiaryTransferWater[]? Water = null, DiaryTransferNote[]? Notes = null,
    DiaryTransferWeight[]? Weights = null, DiaryTransferActivity[]? Activities = null, DiaryTransferTargets? Targets = null,
    CustomFoodTransfer[]? CustomFoods = null, SavedMealTransfer[]? SavedMeals = null, MealDraftTransfer[]? MealDrafts = null,
    ScheduledTarget[]? Calendar = null, ReportPreferences? Reports = null);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(AndroidDiaryDocument))]
internal sealed partial class AndroidDiaryJsonContext : JsonSerializerContext;
