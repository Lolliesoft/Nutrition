using Android.Content;
using Android.Provider;
using CalorieContext.Core;
using Microsoft.Data.Sqlite;
using AndroidUri = Android.Net.Uri;
using Document = Android.Provider.DocumentsContract.Document;
using static CalorieContext.Mobile.AndroidFileDocument;

namespace CalorieContext.Mobile;

internal sealed record SharedDiaryDocument(AndroidSharedDiaryFolder Folder, string Name, EncryptedDiaryFile.LockedDiary Contents);

internal sealed record AndroidSharedDiaryFolder(string Location, string Name)
{
    private const string FolderKey = "diary_exchange_folder";
    private const string NameKey = "diary_exchange_folder_name";
    private const string SentKey = "diary_exchange_last_sent";
    private const string ImportedKey = "diary_exchange_last_imported";
    private const ActivityFlags Access = ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission;
    private const string BinaryMimeType = "application/octet-stream";

    internal static AndroidSharedDiaryFolder? Load()
    {
        string location = Preferences.Default.Get(FolderKey, "");
        return location.Length == 0 ? null : new(location, Preferences.Default.Get(NameKey, "Shared diary folder"));
    }

    internal DateTime LastSent => Preferences.Default.Get(SentKey, DateTime.MinValue);
    internal DateTime LastImported => Preferences.Default.Get(ImportedKey, DateTime.MinValue);

    internal bool HasAccess => Resolver.PersistedUriPermissions?.Any(permission =>
        permission.Uri?.ToString() == Location && permission.IsReadPermission && permission.IsWritePermission) == true;

    internal static AndroidSharedDiaryFolder Connect(AndroidUri tree, ActivityFlags flags)
    {
        if ((flags & Access) != Access)
            throw new IOException("Choose a folder that allows reading and writing files.");
        using var root = RootDocument(tree);
        string name = ReadFolderName(root);
        Resolver.TakePersistableUriPermission(tree, Access);

        var before = Load();
        string location = tree.ToString() ?? throw new IOException("The selected folder has no usable address.");
        Preferences.Default.Set(FolderKey, location);
        Preferences.Default.Set(NameKey, name);
        if (before?.Location != location)
        {
            Preferences.Default.Remove(SentKey);
            Preferences.Default.Remove(ImportedKey);
            if (before is not null)
                ReleaseAccess(before.Location);
        }
        return new(location, name);
    }

    internal void CheckFolder()
    {
        using var tree = OpenTree();
        using var root = RootDocument(tree);
        ReadFolderName(root);
    }

    internal SharedDiaryDocument? FindWindowsDiary()
    {
        using var tree = OpenTree();
        var latest = FindWindowsDocument(tree, default, out bool loading);
        if (latest is null)
        {
            if (loading)
                throw new IOException("The folder is still loading. Check for updates again in a moment.");
            return null;
        }
        using var file = DiaryDocumentUri(tree, latest.Id);
        using var stream = OpenRead(file);
        return new(this, latest.Name, EncryptedDiaryFile.ReadLocked(stream));
    }

    internal static SharedDiaryNotice CheckForUpdate(DiaryStore diary, CancellationToken token)
    {
        var folder = Load();
        if (folder is null)
            return SharedDiaryNotice.None;

        try
        {
            using var tree = folder.OpenTree();
            var latest = FindWindowsDocument(tree, token, out bool loading);
            if (loading)
                return SharedDiaryNotice.TryAgain;
            if (latest is null)
                return SharedDiaryNotice.None;
            using var document = DiaryDocumentUri(tree, latest.Id);
            using var stream = OpenRead(document);
            string fingerprint = EncryptedDiaryFile.ReadFingerprint(stream, token);
            return diary.HasReviewedSharedFile(fingerprint) ? SharedDiaryNotice.None : SharedDiaryNotice.UpdateAvailable;
        }
        catch (Exception error) when (error is InvalidDataException or FileNotFoundException or Java.IO.FileNotFoundException or SqliteException)
        {
            return SharedDiaryNotice.TryAgain;
        }
        catch (Exception error) when (IsFolderError(error))
        {
            return SharedDiaryNotice.ReconnectFolder;
        }
    }

    internal static bool IsFolderError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ActivityNotFoundException
            or Java.IO.IOException or Java.Lang.RuntimeException;

    private static FolderDocument? FindWindowsDocument(AndroidUri tree, CancellationToken token, out bool loading)
    {
        token.ThrowIfCancellationRequested();
        using var root = RootDocument(tree);
        ReadFolderName(root);
        using var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree))
            ?? throw new IOException("The shared folder is unavailable.");
        using var rows = Resolver.Query(children, [Document.ColumnDocumentId, Document.ColumnDisplayName, Document.ColumnMimeType],
            null, null, null) ?? throw new IOException("The shared folder could not be read.");

        var latest = SharedDiaryExchange.FindLatest(ReadFiles(), file => file.Name, DiaryTransferSource.Windows, token);
        loading = rows.Extras?.GetBoolean(DocumentsContract.ExtraLoading) == true;
        return latest;

        IEnumerable<FolderDocument> ReadFiles()
        {
            while (rows.MoveToNext())
            {
                token.ThrowIfCancellationRequested();
                if (rows.GetString(2) != Document.MimeTypeDir && rows.GetString(0) is { Length: > 0 } id &&
                    rows.GetString(1) is { Length: > 0 } name)
                    yield return new(id, name);
            }
        }
    }

    private static AndroidUri DiaryDocumentUri(AndroidUri tree, string id) =>
        DocumentsContract.BuildDocumentUriUsingTree(tree, id) ?? throw new IOException("The Windows diary file is unavailable.");

    internal void Send(Action<Stream> encrypt)
    {
        using var tree = OpenTree();
        using var root = RootDocument(tree);
        ReadFolderName(root);
        string cache = Path.Combine(FileSystem.CacheDirectory, $"diary-exchange-{Guid.NewGuid():N}.tmp");
        using var encrypted = new FileStream(cache, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 65536, options: FileOptions.DeleteOnClose);
        encrypt(encrypted);
        var sentAt = DateTimeOffset.UtcNow;
        string name = SharedDiaryExchange.CreateFileName(DiaryTransferSource.Android, sentAt);

        // Publish by renaming a staged file when the document provider supports it.
        using var pending = CreateFile(root, name + ".partial");
        bool published = false;
        try
        {
            if (DocumentFlags(pending).HasFlag(DocumentContractFlags.SupportsRename))
            {
                Save(pending, encrypted);
                using var saved = DocumentsContract.RenameDocument(Resolver, pending, name)
                    ?? throw new IOException("The shared folder could not finish saving the diary file.");
                published = true;
            }
        }
        finally
        {
            if (!published)
                DiscardNewDocument(pending);
        }
        if (!published)
        {
            // Some providers can create files but cannot rename them. The receiver still authenticates the entire file.
            using var final = CreateFile(root, name);
            Save(final, encrypted);
        }
        if (Load()?.Location == Location)
            Preferences.Default.Set(SentKey, sentAt.UtcDateTime);
    }

    internal void MarkImported()
    {
        if (Load()?.Location == Location)
            Preferences.Default.Set(ImportedKey, DateTime.UtcNow);
    }

    private AndroidUri OpenTree()
    {
        if (!HasAccess)
            throw new IOException("The shared folder is unavailable. Choose the folder again.");
        return AndroidUri.Parse(Location) ?? throw new IOException("The shared folder is unavailable.");
    }

    private static AndroidUri RootDocument(AndroidUri tree) =>
        DocumentsContract.BuildDocumentUriUsingTree(tree, DocumentsContract.GetTreeDocumentId(tree))
        ?? throw new IOException("The shared folder is unavailable.");

    private static string ReadFolderName(AndroidUri root)
    {
        using var folder = Resolver.Query(root, [Document.ColumnDisplayName, Document.ColumnMimeType, Document.ColumnFlags], null, null, null);
        if (folder?.MoveToFirst() != true || folder.GetString(1) != Document.MimeTypeDir)
            throw new IOException("The shared folder is unavailable. Choose the folder again.");
        if (!((DocumentContractFlags)folder.GetInt(2)).HasFlag(DocumentContractFlags.DirSupportsCreate))
            throw new IOException("Choose a folder that allows reading and writing files.");
        return folder.GetString(0) ?? "Shared diary folder";
    }

    private static DocumentContractFlags DocumentFlags(AndroidUri document)
    {
        using var rows = Resolver.Query(document, [Document.ColumnFlags], null, null, null);
        return rows?.MoveToFirst() == true ? (DocumentContractFlags)rows.GetInt(0) : 0;
    }

    private static AndroidUri CreateFile(AndroidUri root, string name) =>
        DocumentsContract.CreateDocument(Resolver, root, BinaryMimeType, name)
        ?? throw new IOException("The shared folder could not create the diary file.");

    private static void ReleaseAccess(string location)
    {
        using var old = AndroidUri.Parse(location);
        if (old is null)
            return;
        try { Resolver.ReleasePersistableUriPermission(old, Access); }
        catch (Java.Lang.RuntimeException) { }
    }

    private sealed record FolderDocument(string Id, string Name);
}
