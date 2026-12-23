using System.Buffers.Binary;
using System.Security.Cryptography;
using CalorieContext.Core;

namespace CalorieContext.Mobile;

// A full backup can contain large documents and photos. Keep memory bounded and
// decrypt only into private scratch space until every record has authenticated.
internal static class AndroidBackupFile
{
    internal const string Extension = ".ccbackup";
    internal const string Hint = "Use 12–256 characters. Keep the password separately. It cannot be reset.";
    internal const int BlockBytes = 256 * 1024;
    private static ReadOnlySpan<byte> Magic => "CCBACKUP"u8;
    private const byte Version = 1;
    private const int TagBytes = 16, HeaderBytes = 41;
    private const int SaltOffset = 17, PrefixOffset = 33;

    internal static FileStream Temporary(string cache) =>
        new(Path.Combine(cache, $"android-backup-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);

    // A document provider can return a pipe with no length or a misleading name.
    // Keep only the locked bytes while the user enters or retries a password.
    internal static (PreparedAndroidBackup? Preview, FileStream? Locked) Open(Stream input, string cache)
    {
        Span<byte> prefix = stackalloc byte[8];
        int read = input.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        bool locked = prefix[..read].SequenceEqual(Magic);
        if (!locked && input.CanSeek)
        {
            input.Position -= read;
            return (DiaryStore.PrepareAndroidBackup(input, cache), null);
        }

        var copy = Temporary(cache);
        bool keep = false;
        try
        {
            copy.Write(prefix[..read]);
            BackupInput.Stage(input, copy, () => BackupInput.AvailableBytes(cache));
            if (!locked) return (DiaryStore.PrepareAndroidBackup(copy, cache), null);
            Span<byte> header = stackalloc byte[HeaderBytes];
            ReadHeader(copy, header);
            copy.Position = 0;
            keep = true;
            return (null, copy);
        }
        finally { if (!keep) copy.Dispose(); }
    }

    internal static PreparedAndroidBackup Unlock(Stream input, string cache, ReadOnlySpan<char> password)
    {
        using var zip = Temporary(cache);
        Decrypt(input, zip, password);
        zip.Position = 0;
        return DiaryStore.PrepareAndroidBackup(zip, cache);
    }

    // Version 1 header: magic, version, plaintext ZIP length (LE), 16 random
    // salt bytes, 8 random nonce-prefix bytes. Each block binds this header
    // and uses a separate nonce ending in its 32-bit big-endian block index.
    internal static void Protect(Stream zip, Stream output, ReadOnlySpan<char> password)
    {
        if (password.Length is < EncryptedDiaryFile.MinimumPassphraseLength or > EncryptedDiaryFile.MaximumPassphraseLength ||
            password.IsWhiteSpace())
            throw new InvalidDataException(Hint);
        zip.Position = 0;
        Span<byte> header = stackalloc byte[HeaderBytes];
        Magic.CopyTo(header);
        header[8] = Version;
        BinaryPrimitives.WriteInt64LittleEndian(header[9..], zip.Length);
        RandomNumberGenerator.Fill(header[SaltOffset..]);
        ValidateLength(zip.Length);
        output.Write(header);
        Transform(zip, output, password, header, zip.Length, encrypt: true);
    }

    internal static void Decrypt(Stream input, Stream destination, ReadOnlySpan<char> password)
    {
        input.Position = 0;
        Span<byte> header = stackalloc byte[HeaderBytes];
        long length = ReadHeader(input, header);
        try
        {
            Transform(input, destination, password, header, length, encrypt: false);
        }
        catch (AuthenticationTagMismatchException error)
        {
            throw new InvalidDataException("The password is incorrect or the backup is damaged. Check the password or try another copy.", error);
        }
    }

    private static long ReadHeader(Stream input, Span<byte> header)
    {
        if (input.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) != HeaderBytes ||
            !header[..8].SequenceEqual(Magic))
            throw new InvalidDataException("The protected backup is incomplete or damaged.");
        if (header[8] != Version)
            throw new InvalidDataException("Use a newer version of CalorieContext to open this protected backup.");
        long length = BinaryPrimitives.ReadInt64LittleEndian(header[9..]);
        ValidateLength(length);
        long blocks = (length + BlockBytes - 1) / BlockBytes;
        if (input.Length != HeaderBytes + length + blocks * TagBytes)
            throw new InvalidDataException("The protected backup size is incorrect. Select a complete copy.");
        return length;
    }

    private static void ValidateLength(long length)
    {
        if (length <= 0 || length > (long)uint.MaxValue * BlockBytes)
            throw new InvalidDataException("The protected backup has an invalid size.");
    }

    private static void Transform(Stream input, Stream output, ReadOnlySpan<char> password,
        ReadOnlySpan<byte> header, long remaining, bool encrypt)
    {
        Span<byte> key = stackalloc byte[32];
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> tag = stackalloc byte[TagBytes];
        header[PrefixOffset..].CopyTo(nonce);
        var plain = new byte[BlockBytes];
        var cipher = new byte[BlockBytes];
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(password, header.Slice(SaltOffset, 16), key, 600_000, HashAlgorithmName.SHA256);
            using var aes = new AesGcm(key, TagBytes);
            for (uint block = 0; remaining > 0; block++)
            {
                int size = (int)Math.Min(remaining, BlockBytes);
                BinaryPrimitives.WriteUInt32BigEndian(nonce[8..], block);
                var data = plain.AsSpan(0, size);
                var encoded = cipher.AsSpan(0, size);
                if (encrypt)
                {
                    input.ReadExactly(data);
                    aes.Encrypt(nonce, data, encoded, tag, header);
                    output.Write(encoded);
                    output.Write(tag);
                }
                else
                {
                    input.ReadExactly(encoded);
                    input.ReadExactly(tag);
                    aes.Decrypt(nonce, encoded, tag, data, header);
                    output.Write(data);
                }
                remaining -= size;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }
}
