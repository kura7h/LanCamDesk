using System.Security.Cryptography;
using System.Text;

namespace LanCamDesk.Desktop.Services;

/// <summary>Encrypts secrets at rest with Windows DPAPI (current user scope).</summary>
public static class SecretProtector
{
    // Optional entropy scopes the blobs to this application.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LanCamDesk.Settings.v1");

    /// <summary>Returns a base64 DPAPI blob, or <c>null</c> for an empty secret.</summary>
    public static string? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return null;
        var plain = Encoding.UTF8.GetBytes(secret);
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// Decrypts a blob created by <see cref="Protect"/>. Returns <c>false</c> when the
    /// blob is corrupt or belongs to a different Windows user/machine.
    /// </summary>
    public static bool TryUnprotect(string? blob, out string secret)
    {
        secret = string.Empty;
        if (string.IsNullOrEmpty(blob)) return true;
        try
        {
            var plain = ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser);
            secret = Encoding.UTF8.GetString(plain);
            CryptographicOperations.ZeroMemory(plain);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }
}
