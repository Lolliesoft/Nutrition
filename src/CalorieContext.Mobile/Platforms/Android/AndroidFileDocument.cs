using Android.Content;
using Android.Provider;
using AndroidUri = Android.Net.Uri;

namespace CalorieContext.Mobile;

internal static class AndroidFileDocument
{
    private static ContentResolver Resolver => Android.App.Application.Context.ContentResolver
        ?? throw new IOException("The Android file provider is unavailable.");

    internal static (string Name, Stream Contents) Open(AndroidUri document, string fallbackName = "Selected backup")
    {
        var resolver = Resolver;
        using var metadata = resolver.Query(document, [IOpenableColumns.DisplayName], null, null, null);
        string name = metadata?.MoveToFirst() == true ? metadata.GetString(0) ?? fallbackName : fallbackName;
        var contents = resolver.OpenInputStream(document) ?? throw new IOException("The selected document could not be opened.");
        return (name, contents);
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

    internal static void DiscardNewDocument(AndroidUri document)
    {
        // The create-document picker returns a new file.
        try { DocumentsContract.DeleteDocument(Resolver, document); }
        catch (Exception error) when (error is Java.IO.IOException or Java.Lang.RuntimeException
            or IOException or UnauthorizedAccessException) { }
    }
}
