using System.Globalization;

namespace CalorieContext.Core;

public static class SharedDiaryExchange
{
    private const string StampFormat = "yyyyMMdd'T'HHmmssfffffff'Z'";
    private const int StampLength = 23;
    private const int IdLength = 32;

    public static string CreateFileName(DiaryTransferSource sender, DateTimeOffset sentAt) =>
        Prefix(sender) + sentAt.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture) + "-" +
        Guid.NewGuid().ToString("N") + EncryptedDiaryFile.Extension;

    public static T? FindLatest<T>(IEnumerable<T> files, Func<T, string> nameOf, DiaryTransferSource sender,
        CancellationToken cancellationToken = default) where T : class
    {
        string prefix = Prefix(sender);
        string? latestName = null;
        T? latest = null;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = nameOf(file);
            if (!IsExchange(name, prefix) || string.CompareOrdinal(name, latestName) <= 0)
                continue;
            latest = file;
            latestName = name;
        }
        return latest;
    }

    private static bool IsExchange(string name, string prefix)
    {
        if (name.Length != prefix.Length + StampLength + 1 + IdLength + EncryptedDiaryFile.Extension.Length ||
            !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.EndsWith(EncryptedDiaryFile.Extension, StringComparison.Ordinal) ||
            name[prefix.Length + StampLength] != '-')
            return false;

        return DateTimeOffset.TryParseExact(name.AsSpan(prefix.Length, StampLength), StampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out _) &&
            Guid.TryParseExact(name.AsSpan(prefix.Length + StampLength + 1, IdLength), "N", out _);
    }

    private static string Prefix(DiaryTransferSource sender) => sender switch
    {
        DiaryTransferSource.Android => "CalorieContext-DiarySync-Android-",
        DiaryTransferSource.Windows => "CalorieContext-DiarySync-Windows-",
        _ => throw new ArgumentOutOfRangeException(nameof(sender))
    };
}
