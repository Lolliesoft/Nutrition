using System.Security.Cryptography;
using System.Text.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace NutritionDiary.Wpf;

internal static class CalendarCredentialProtection
{
    internal static async Task<byte[]> ProtectAsync(CalendarCredential credential)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(credential);
        try
        {
            var protectedBuffer = await new DataProtectionProvider("LOCAL=user").ProtectAsync(CryptographicBuffer.CreateFromByteArray(plain));
            CryptographicBuffer.CopyToByteArray(protectedBuffer, out var encrypted);
            return encrypted;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    internal static async Task<CalendarCredential> UnprotectAsync(byte[] encrypted)
    {
        var buffer = await new DataProtectionProvider().UnprotectAsync(CryptographicBuffer.CreateFromByteArray(encrypted));
        CryptographicBuffer.CopyToByteArray(buffer, out var plain);
        try
        {
            return JsonSerializer.Deserialize<CalendarCredential>(plain) ??
                throw new CalendarSyncException("The calendar credentials could not be read. Sign in again to reconnect.");
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
