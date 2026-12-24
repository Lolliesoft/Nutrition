using Android.Content;
using Android.Provider;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

internal static class AndroidFileDocument
{
    internal static ContentResolver Resolver => Android.App.Application.Context.ContentResolver
        ?? throw new IOException("The Android file provider is unavailable.");

    internal static (string Name, Stream Contents) Open(AndroidUri document, string fallbackName = "Selected backup") =>
        (ReadName(document, fallbackName), OpenRead(document));

    internal static string ReadName(AndroidUri document, string fallbackName)
    {
        using var metadata = Resolver.Query(document, [IOpenableColumns.DisplayName], null, null, null);
        return metadata?.MoveToFirst() == true ? metadata.GetString(0) ?? fallbackName : fallbackName;
    }

    internal static Stream OpenRead(AndroidUri document) => Resolver.OpenInputStream(document)
        ?? throw new IOException("The selected document could not be opened.");

    internal static string ReadHealthDocumentMimeType(AndroidUri document, string name)
    {
        var type = HealthDocument.NormalizeMimeType(Resolver.GetType(document));
        return ResolveHealthDocumentMimeType(name, type);
    }

    internal static string ResolveHealthDocumentMimeType(string name, string? type)
    {
        if (type is not null and not "application/octet-stream")
            return type;
        string extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return HealthDocument.NormalizeMimeType(Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension))
            ?? "application/octet-stream";
    }

    internal static void Save(AndroidUri document, Stream contents)
    {
        try
        {
            contents.Position = 0;
            using var output = Resolver.OpenOutputStream(document, "wt")
                ?? throw new IOException("The selected location could not be opened for writing.");
            contents.CopyTo(output);
            output.Flush();
        }
        catch
        {
            DiscardNewDocument(document);
            throw;
        }
    }

    internal static void SaveVerified(AndroidUri document, Stream contents)
    {
        Save(document, contents);
        // Leave the newly written file intact if its provider is briefly offline.
        using var saved = OpenRead(document);
        DiaryStore.VerifyDelivery(contents, saved);
    }

    internal static Task<bool> SavePdfAsync(MainActivity activity, string fileName, Action<Stream> write,
        PremiumFeature? required = null) =>
        SaveAsync(activity, fileName, "application/pdf", write, required: required);

    internal static async Task<bool> SaveAsync(MainActivity activity, string fileName, string mimeType, Action<Stream> write,
        bool verify = false, PremiumFeature? required = null)
    {
        string cachePath = Path.Combine(FileSystem.CacheDirectory, $"document-{Guid.NewGuid():N}.tmp");
        using var copy = new FileStream(cachePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 65536, options: FileOptions.DeleteOnClose);
        await Task.Run(() => write(copy));
        using var destination = await activity.CreateDocumentAsync(fileName, mimeType);
        if (destination is null)
            return false;
        // The system picker can stay open across a subscription boundary.
        if (required is { } feature && !PremiumAccess.Allows(feature))
        {
            DiscardNewDocument(destination);
            return false;
        }
        await Task.Run(() =>
        {
            if (verify) SaveVerified(destination, copy);
            else Save(destination, copy);
        });
        return true;
    }

    internal static void DiscardNewDocument(AndroidUri document)
    {
        // The create-document picker returns a new file.
        try { DocumentsContract.DeleteDocument(Resolver, document); }
        catch (Exception error) when (error is Java.IO.IOException or Java.Lang.RuntimeException
            or IOException or UnauthorizedAccessException) { }
    }
}
