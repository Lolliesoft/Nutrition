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
    private const long MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxEntries = 100_000;

    public DiaryTransferWater[] Water { get; init; } = [];
    public DiaryTransferNote[] Notes { get; init; } = [];
    public DiaryTransferWeight[] Weights { get; init; } = [];
    public bool HasContents => Entries.Length > 0 || Water.Length > 0 || Notes.Length > 0 || Weights.Length > 0;

    public void Write(Stream output)
    {
        Validate();
        int version = Weights.Length > 0 ? WeightsVersion : Notes.Length > 0 ? NotesVersion
            : Water.Length > 0 ? WaterVersion : FoodOnlyVersion;
        JsonSerializer.Serialize(output, new AndroidDiaryDocument(FileKind, version, Start, End, Entries,
                Water.Length == 0 ? null : Water, Notes.Length == 0 ? null : Notes, Weights.Length == 0 ? null : Weights),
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
        if (document.Version is < FoodOnlyVersion or > WeightsVersion)
            throw new InvalidDataException("This diary file requires a newer version of CalorieContext.");
        if (document.Version == FoodOnlyVersion && document.Water is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid water section.");
        if (document.Version < NotesVersion && document.Notes is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid notes section.");
        if (document.Version < WeightsVersion && document.Weights is { Length: > 0 })
            throw new InvalidDataException("This diary file has an invalid weight section.");

        var file = new AndroidDiaryFile(document.Start, document.End, document.Entries)
        {
            Water = document.Water ?? [],
            Notes = document.Notes ?? [],
            Weights = document.Weights ?? []
        };
        file.Validate();
        return file;
    }

    private void Validate()
    {
        if (Start > End || Entries is null)
            throw new InvalidDataException("The Android diary file has an invalid date range or is missing its food entries.");
        if (Entries.Length > MaxEntries)
            throw new InvalidDataException("This file has too many diary entries. Choose a shorter date range.");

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
    }

    private static bool ValidText(string? text) => text is { Length: <= 8192 } && !string.IsNullOrWhiteSpace(text);

    public string DescribeContents()
    {
        var parts = new List<string>(4);
        if (Entries.Length > 0)
            parts.Add($"{Entries.Length:N0} food {(Entries.Length == 1 ? "entry" : "entries")}");
        if (Water.Length > 0)
            parts.Add($"water for {Water.Length:N0} {(Water.Length == 1 ? "day" : "days")}");
        if (Notes.Length > 0)
            parts.Add($"{Notes.Length:N0} diary note {(Notes.Length == 1 ? "record" : "records")}");
        if (Weights.Length > 0)
            parts.Add($"{Weights.Length:N0} weight {(Weights.Length == 1 ? "record" : "records")}");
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
    internal bool IsFinite => Additional.IsFinite && new[] { Calories, Protein, Carbs, Fat, Fiber, SaturatedFat,
        Cholesterol, Sodium, TotalSugars, Calcium, AddedSugars, Potassium, Phosphorus }
        .All(amount => amount is null || double.IsFinite(amount.Value));
}

public readonly record struct AdditionalDiaryNutrients(double? TransFat, double? VitaminD, double? Iron,
    double? Magnesium, double? Zinc, double? Selenium)
{
    public AdditionalDiaryNutrients Scale(double factor) => new(TransFat * factor, VitaminD * factor, Iron * factor,
        Magnesium * factor, Zinc * factor, Selenium * factor);

    public bool IsFinite => new[] { TransFat, VitaminD, Iron, Magnesium, Zinc, Selenium }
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
    DiaryTransferWeight[]? Weights = null);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(AndroidDiaryDocument))]
internal sealed partial class AndroidDiaryJsonContext : JsonSerializerContext;
