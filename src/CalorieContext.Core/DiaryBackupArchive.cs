using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CalorieContext.Core;

public static class DiaryBackupArchive
{
    private const string Format = "CalorieContext.DiaryBackup";
    private const string AndroidFormat = "CalorieContext.AndroidBackup";
    private const int FormatVersion = 1;
    private const string ManifestName = "backup.json";
    private const string DatabaseName = "diary.sqlite";

    public static void Write(Stream database, Stream archive, DateTimeOffset createdAt) =>
        Write(database, archive, createdAt, Format);

    public static void WriteAndroid(Stream database, Stream archive, DateTimeOffset createdAt) =>
        Write(database, archive, createdAt, AndroidFormat);

    private static void Write(Stream database, Stream archive, DateTimeOffset createdAt, string format)
    {
        database.Position = 0;
        var manifest = new DiaryBackupManifest(format, FormatVersion, createdAt, database.Length,
            Convert.ToHexString(SHA256.HashData(database)));
        database.Position = 0;

        using var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true);
        using (var entry = zip.CreateEntry(ManifestName).Open())
            JsonSerializer.Serialize(entry, manifest, DiaryBackupJsonContext.Default.DiaryBackupManifest);
        using var snapshot = zip.CreateEntry(DatabaseName, CompressionLevel.Fastest).Open();
        database.CopyTo(snapshot);
    }

    public static DateTimeOffset Extract(Stream archive, Stream database) => Extract(archive, database, Format);

    public static DateTimeOffset ExtractAndroid(Stream archive, Stream database) => Extract(archive, database, AndroidFormat);

    public static DateTimeOffset Extract(Stream archive, Stream database, long availableBytes) =>
        Extract(archive, database, Format, availableBytes);

    public static DateTimeOffset ExtractAndroid(Stream archive, Stream database, long availableBytes) =>
        Extract(archive, database, AndroidFormat, availableBytes);

    private static DateTimeOffset Extract(Stream archive, Stream database, string format, long availableBytes = long.MaxValue)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        var metadata = zip.GetEntry(ManifestName);
        var snapshot = zip.GetEntry(DatabaseName);
        if (zip.Entries.Count != 2 || metadata is null || metadata.Length is < 1 or > 16_384 || snapshot is null)
            throw new InvalidDataException(format == AndroidFormat
                ? "Choose a ZIP created by Export Android backup."
                : "Choose a ZIP created by CalorieContext's Create backup command.");

        byte[] bytes = new byte[(int)metadata.Length];
        using (var entry = metadata.Open())
        {
            entry.ReadExactly(bytes);
            if (entry.ReadByte() != -1)
                throw new InvalidDataException("The backup details are damaged.");
        }

        DiaryBackupManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(bytes, DiaryBackupJsonContext.Default.DiaryBackupManifest);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The backup details are damaged.", error);
        }
        if (manifest?.Kind == AndroidFormat && format == Format)
            throw new InvalidDataException("This ZIP is a CalorieContext Android backup. Choose a Windows backup ZIP.");
        if (manifest?.Kind == Format && format == AndroidFormat)
            throw new InvalidDataException("This is a Windows backup. Use Import Windows backup from the food diary menu.");
        if (manifest is null || manifest.Kind != format || manifest.Version != FormatVersion)
            throw new InvalidDataException("Use a version of CalorieContext that supports this backup.");
        if (manifest.DatabaseBytes < 1 || snapshot.Length != manifest.DatabaseBytes || manifest.CreatedAt == default)
            throw new InvalidDataException("The backup is incomplete or damaged.");
        if (manifest.DatabaseBytes > availableBytes)
            throw new InvalidDataException("There isn’t enough storage to unpack this backup. Free space and choose the file again.");

        using var input = snapshot.Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        long remaining = manifest.DatabaseBytes;
        while (remaining > 0)
        {
            var chunk = buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining));
            input.ReadExactly(chunk);
            database.Write(chunk);
            hash.AppendData(chunk);
            remaining -= chunk.Length;
        }
        if (input.ReadByte() != -1 || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup's diary data failed its integrity check.");

        return manifest.CreatedAt;
    }
}

internal sealed record DiaryBackupManifest(string Kind, int Version, DateTimeOffset CreatedAt, long DatabaseBytes, string Sha256);

[JsonSerializable(typeof(DiaryBackupManifest))]
internal sealed partial class DiaryBackupJsonContext : JsonSerializerContext;
