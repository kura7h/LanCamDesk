using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace LanCamDesk.Desktop.Services;

/// <summary>
/// Removes credentials from text before it is logged or displayed.
/// Combines pattern-based redaction (URIs with user info, JSON password
/// fields) with literal redaction of secrets registered at runtime.
/// </summary>
public sealed partial class LogRedactor
{
    public const string Mask = "***";

    private readonly ConcurrentDictionary<string, byte> _secrets = new(StringComparer.Ordinal);

    [GeneratedRegex(@"(?<scheme>[a-zA-Z][a-zA-Z0-9+.\-]*://)(?<userinfo>[^/\s@""']+)@", RegexOptions.CultureInvariant)]
    private static partial Regex UriUserInfoRegex();

    [GeneratedRegex(@"(?<key>""?[A-Za-z_]*(?:password|passwd|pwd|secret|token|stok)[A-Za-z_]*""?\s*[:=]\s*)(?<value>""(?:[^""\\]|\\.)*""|[^\s,;}&]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();

    /// <summary>Registers a secret so every literal occurrence (raw and URL-encoded) is masked.</summary>
    public void RegisterSecret(string? secret)
    {
        // Very short values would mask unrelated text; they are still covered by patterns.
        if (string.IsNullOrEmpty(secret) || secret.Length < 3) return;
        _secrets.TryAdd(secret, 0);
        var encoded = Uri.EscapeDataString(secret);
        if (encoded != secret) _secrets.TryAdd(encoded, 0);
    }

    public void ClearSecrets() => _secrets.Clear();

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

        var result = UriUserInfoRegex().Replace(text, m => m.Groups["scheme"].Value + Mask + "@");
        result = KeyValueSecretRegex().Replace(result, m =>
        {
            var value = m.Groups["value"].Value;
            var quoted = value.StartsWith('"');
            return m.Groups["key"].Value + (quoted ? $"\"{Mask}\"" : Mask);
        });

        // Longest first so a secret containing another secret is fully masked.
        foreach (var secret in _secrets.Keys.OrderByDescending(s => s.Length))
        {
            result = result.Replace(secret, Mask, StringComparison.Ordinal);
        }

        return result;
    }
}
