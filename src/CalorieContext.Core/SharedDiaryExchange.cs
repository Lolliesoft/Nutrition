using System.Globalization;

namespace CalorieContext.Core;

public readonly record struct SharedDiaryCandidate(string Location, string Name);

public sealed record SharedDiaryInboxItem(string Location, string Name, DiaryTransferSource Source, DateTimeOffset SentAt,
    string Fingerprint)
{
    public string Sender => Source.ToString();
    public string LocalSentTime => SentAt.ToLocalTime().ToString("G");
    public string ReviewDescription => $"Review update from {Sender} sent {LocalSentTime}";
}

public sealed record SharedDiaryInbox(IReadOnlyList<SharedDiaryInboxItem> Pending, int FileCount, int Unreadable, bool IsLoading = false)
{
    public SharedDiaryCheckResult CheckResult => Pending.Count > 0
        ? new(SharedDiaryNotice.UpdateAvailable, Pending.Count)
        : IsLoading || Unreadable > 0 ? new(SharedDiaryNotice.TryAgain) : default;

    public string StatusText
    {
        get
        {
            var lines = new List<string>();
            if (Pending.Count > 0)
                lines.Add(SharedDiaryUpdateCheck.PendingLabel(Pending.Count) + ".");
            if (IsLoading)
                lines.Add("The shared folder is still loading. Check for updates again in a moment.");
            if (Unreadable > 0)
                lines.Add(Unreadable == 1 ? "One diary file could not be read. Check for updates again to retry."
                    : $"{Unreadable:N0} diary files could not be read. Check for updates again to retry.");
            if (lines.Count == 0)
                lines.Add(FileCount == 0 ? "No incoming diary files in this folder yet." : "You’re up to date. All shared diary files have been reviewed.");
            return string.Join("\n", lines);
        }
    }
}

public static class SharedDiaryExchange
{
    private const string StampFormat = "yyyyMMdd'T'HHmmssfffffff'Z'";
    private const int StampLength = 23;
    private const int IdLength = 32;

    public static string CreateFileName(DiaryTransferSource sender, DateTimeOffset sentAt) =>
        Prefix(sender) + sentAt.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture) + "-" +
        Guid.NewGuid().ToString("N") + EncryptedDiaryFile.Extension;

    public static SharedDiaryInbox ReadInbox(IEnumerable<SharedDiaryCandidate> files, Func<string, Stream> open,
        DiaryTransferSource sender, IReadOnlySet<string> reviewed, CancellationToken cancellationToken = default,
        Predicate<Exception>? isProviderFileError = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string prefix = Prefix(sender);
        var candidates = new List<(SharedDiaryCandidate File, DateTimeOffset SentAt)>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryReadSentAt(file.Name, prefix, out var sentAt))
                candidates.Add((file, sentAt));
        }

        var pending = new List<SharedDiaryInboxItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int unreadable = 0;
        foreach (var (file, sentAt) in candidates.OrderBy(item => item.SentAt).ThenBy(item => item.File.Name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fingerprint;
            try
            {
                using var stream = open(file.Location);
                fingerprint = EncryptedDiaryFile.ReadFingerprint(stream, cancellationToken);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException ||
                isProviderFileError?.Invoke(error) == true)
            {
                unreadable++;
                continue;
            }
            if (!reviewed.Contains(fingerprint) && seen.Add(fingerprint))
                pending.Add(new(file.Location, file.Name, sender, sentAt, fingerprint));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(pending, candidates.Count, unreadable);
    }

    public static EncryptedDiaryFile.LockedDiary ReadSelected(Stream input, SharedDiaryInboxItem item)
    {
        var file = EncryptedDiaryFile.ReadLocked(input);
        if (file.Fingerprint != item.Fingerprint)
            throw new InvalidDataException("This diary file changed. Check for updates and select it again.");
        return file;
    }

    private static bool TryReadSentAt(string name, string prefix, out DateTimeOffset sentAt)
    {
        sentAt = default;
        if (name.Length != prefix.Length + StampLength + 1 + IdLength + EncryptedDiaryFile.Extension.Length ||
            !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.EndsWith(EncryptedDiaryFile.Extension, StringComparison.Ordinal) ||
            name[prefix.Length + StampLength] != '-')
            return false;

        return DateTimeOffset.TryParseExact(name.AsSpan(prefix.Length, StampLength), StampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out sentAt) &&
            Guid.TryParseExact(name.AsSpan(prefix.Length + StampLength + 1, IdLength), "N", out _);
    }

    private static string Prefix(DiaryTransferSource sender) => sender switch
    {
        DiaryTransferSource.Android => "CalorieContext-DiarySync-Android-",
        DiaryTransferSource.Windows => "CalorieContext-DiarySync-Windows-",
        _ => throw new ArgumentOutOfRangeException(nameof(sender))
    };
}
