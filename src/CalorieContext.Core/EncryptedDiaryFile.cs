using System.Buffers.Binary;
using System.Security.Cryptography;

namespace CalorieContext.Core;

public enum DiaryTransferSource : byte { Android = 1, Windows = 2 }

public static class EncryptedDiaryFile
{
    public const string Extension = ".ccdiary";
    public const int MinimumPassphraseLength = 12;
    public const int MaximumPassphraseLength = 256;
    public const string PassphraseHint = "Use a passphrase of at least 12 characters. You’ll need it to open this file.";

    private const byte Version = 1;
    private const int MaxPayloadBytes = 16 * 1024 * 1024;
    private const int Iterations = 600_000;
    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    // Header: signature, format version, exporting platform, little-endian payload length, salt, nonce.
    private static ReadOnlySpan<byte> Signature => "CCDIARY\0"u8;
    private const int VersionOffset = 8;
    private const int SourceOffset = VersionOffset + 1;
    private const int LengthOffset = SourceOffset + 1;
    private const int SaltOffset = LengthOffset + sizeof(int);
    private const int NonceOffset = SaltOffset + SaltSize;
    private const int HeaderSize = NonceOffset + NonceSize;

    public static bool CanUnlock(string? passphrase) =>
        passphrase is { Length: > 0 and <= MaximumPassphraseLength } && !string.IsNullOrWhiteSpace(passphrase);

    public static bool CanProtect(string? passphrase) =>
        passphrase is { Length: >= MinimumPassphraseLength } && CanUnlock(passphrase);

    public static void Write(Stream output, AndroidDiaryFile diary, DiaryTransferSource source, string passphrase)
    {
        if (!CanProtect(passphrase))
            throw new ArgumentException(PassphraseHint, nameof(passphrase));
        if (source is not (DiaryTransferSource.Android or DiaryTransferSource.Windows))
            throw new ArgumentOutOfRangeException(nameof(source));

        using var payload = new DiaryPayloadBuffer();
        try
        {
            diary.Write(payload);
            int length = (int)payload.Length;
            Span<byte> header = stackalloc byte[HeaderSize];
            Signature.CopyTo(header);
            header[VersionOffset] = Version;
            header[SourceOffset] = (byte)source;
            BinaryPrimitives.WriteInt32LittleEndian(header[LengthOffset..], length);
            RandomNumberGenerator.Fill(header[SaltOffset..]);

            var ciphertext = new byte[length];
            Span<byte> tag = stackalloc byte[TagSize];
            Span<byte> key = stackalloc byte[KeySize];
            try
            {
                Derive(passphrase, header, key);
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(header[NonceOffset..], payload.GetBuffer().AsSpan(0, length), ciphertext, tag, header);
            }
            finally { CryptographicOperations.ZeroMemory(key); }

            output.Write(header);
            output.Write(ciphertext);
            output.Write(tag);
        }
        finally { CryptographicOperations.ZeroMemory(payload.GetBuffer().AsSpan(0, (int)payload.Length)); }
    }

    public static AndroidDiaryFile Read(Stream input, DiaryTransferSource expectedSource, string passphrase)
    {
        if (!CanUnlock(passphrase))
            throw new ArgumentException("Enter the passphrase for the diary file.", nameof(passphrase));
        return ReadLocked(input).Unlock(expectedSource, passphrase);
    }

    public static LockedDiary ReadLocked(Stream input)
    {
        var header = new byte[HeaderSize];
        int length = ReadHeader(input, header);
        var ciphertext = new byte[length];
        var tag = new byte[TagSize];
        ReadExactly(input, ciphertext);
        ReadExactly(input, tag);
        CheckEnd(input);
        return new LockedDiary(header, ciphertext, tag);
    }

    public static string ReadFingerprint(Stream input, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[HeaderSize];
        int remaining = ReadHeader(input, header) + TagSize;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        var buffer = new byte[Math.Min(remaining, 65536)];
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var part = buffer.AsSpan(0, Math.Min(remaining, buffer.Length));
            ReadExactly(input, part);
            hash.AppendData(part);
            remaining -= part.Length;
        }
        cancellationToken.ThrowIfCancellationRequested();
        CheckEnd(input);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static int ReadHeader(Stream input, Span<byte> header)
    {
        ReadExactly(input, header);
        if (!header[..VersionOffset].SequenceEqual(Signature))
            throw new InvalidDataException("Choose an encrypted CalorieContext diary file (.ccdiary).");
        if (header[VersionOffset] != Version)
            throw new InvalidDataException("This encrypted diary file requires a newer version of CalorieContext.");

        int length = BinaryPrimitives.ReadInt32LittleEndian(header[LengthOffset..]);
        if (length is < 1 or > MaxPayloadBytes ||
            input.CanSeek && input.Length - input.Position != length + TagSize)
            throw new InvalidDataException("The encrypted diary file is incomplete or has an invalid size.");

        return length;
    }

    private static void CheckEnd(Stream input)
    {
        if (input.ReadByte() != -1)
            throw new InvalidDataException("The encrypted diary file contains unexpected data.");
    }

    public sealed class LockedDiary
    {
        private readonly byte[] header;
        private readonly byte[] ciphertext;
        private readonly byte[] tag;
        private string? fingerprint;

        internal LockedDiary(byte[] header, byte[] ciphertext, byte[] tag)
        {
            this.header = header;
            this.ciphertext = ciphertext;
            this.tag = tag;
        }

        public string Fingerprint => fingerprint ??= CalculateFingerprint();

        private string CalculateFingerprint()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(header);
            hash.AppendData(ciphertext);
            hash.AppendData(tag);
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        public AndroidDiaryFile Unlock(DiaryTransferSource expectedSource, string passphrase)
        {
            if (!CanUnlock(passphrase))
                throw new ArgumentException("Enter the passphrase for the diary file.", nameof(passphrase));
            var plaintext = new byte[ciphertext.Length];
            Span<byte> key = stackalloc byte[KeySize];
            try
            {
                Derive(passphrase, header, key);
                using (var aes = new AesGcm(key, TagSize))
                    aes.Decrypt(header.AsSpan(NonceOffset), ciphertext, tag, plaintext, header);
                if (header[SourceOffset] != (byte)expectedSource)
                    throw new InvalidDataException(expectedSource == DiaryTransferSource.Windows
                        ? "On Android, choose an encrypted diary file exported from CalorieContext for Windows."
                        : "On Windows, choose an encrypted diary file exported from CalorieContext for Android.");

                using var diary = new MemoryStream(plaintext, writable: false);
                return AndroidDiaryFile.ReadContents(diary);
            }
            catch (AuthenticationTagMismatchException error)
            {
                throw new InvalidDataException("The passphrase is incorrect or the encrypted diary file is damaged.", error);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private static void Derive(string passphrase, ReadOnlySpan<byte> header, Span<byte> key) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase.AsSpan(), header.Slice(SaltOffset, SaltSize), key, Iterations, HashAlgorithmName.SHA256);

    private static void ReadExactly(Stream input, Span<byte> buffer)
    {
        try { input.ReadExactly(buffer); }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The encrypted diary file is incomplete.", error);
        }
    }

    private sealed class DiaryPayloadBuffer : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            CheckSize(buffer.Length);
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            CheckSize(count);
            base.Write(buffer, offset, count);
        }

        private void CheckSize(int count)
        {
            if (Position + count > MaxPayloadBytes)
                throw new InvalidDataException("This diary export is too large. Choose a shorter date range.");
        }
    }
}
