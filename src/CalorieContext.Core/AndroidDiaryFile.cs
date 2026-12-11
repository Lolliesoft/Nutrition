using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public sealed record AndroidDiaryFile(DateOnly Start, DateOnly End, AndroidDiaryFood[] Entries)
{
    internal const string FileKind = "CalorieContext.AndroidDiary";
    private const int FileVersion = 1;
    private const long MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxEntries = 100_000;

    public void Write(Stream output)
    {
        Validate();
        JsonSerializer.Serialize(output, new AndroidDiaryDocument(FileKind, FileVersion, Start, End, Entries),
            AndroidDiaryJsonContext.Default.AndroidDiaryDocument);
        if (output.CanSeek && output.Length > MaxFileBytes)
            throw new InvalidDataException("This diary export is too large. Choose a shorter date range.");
    }

    public static AndroidDiaryFile Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length is < 1 or > MaxFileBytes)
            throw new InvalidDataException("Choose a diary file of up to 64 MB exported by CalorieContext for Android.");

        AndroidDiaryDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(input, AndroidDiaryJsonContext.Default.AndroidDiaryDocument);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The Android diary file is incomplete or unreadable.", error);
        }
        if (document?.Kind != FileKind)
            throw new InvalidDataException("On Android, use Export diary to Windows to create the diary file.");
        if (document.Version != FileVersion)
            throw new InvalidDataException("This diary file requires a newer version of CalorieContext for Windows.");

        var file = new AndroidDiaryFile(document.Start, document.End, document.Entries);
        file.Validate();
        return file;
    }

    private void Validate()
    {
        if (Start > End || Entries is null)
            throw new InvalidDataException("The Android diary file has an invalid date range or is missing its food entries.");
        if (Entries.Length > MaxEntries)
            throw new InvalidDataException("This file has too many diary entries. Choose a shorter date range on Android.");

        var ids = new HashSet<Guid>();
        foreach (var entry in Entries)
        {
            if (entry is null || entry.Id == Guid.Empty || !ids.Add(entry.Id) || entry.Day < Start || entry.Day > End ||
                !ValidText(entry.Meal) || !ValidText(entry.Name) || !ValidText(entry.Serving) ||
                !double.IsFinite(entry.Quantity) || entry.Quantity <= 0 || entry.Nutrition is null || !entry.Nutrition.IsFinite ||
                (entry.WindowsOrigin is string origin && !IsWindowsFingerprint(origin)))
                throw new InvalidDataException("The Android diary file contains an invalid or repeated food entry.");
        }
    }

    private static bool ValidText(string? text) => text is { Length: <= 8192 } && !string.IsNullOrWhiteSpace(text);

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
    [property: JsonRequired] AndroidDiaryFood[] Entries);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(AndroidDiaryDocument))]
internal sealed partial class AndroidDiaryJsonContext : JsonSerializerContext;
