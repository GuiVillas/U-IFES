using System.Globalization;

namespace Urna.Admin.Infrastructure;

/// <summary>Comparação para buscas: ignora maiúsculas e acentos ("jose" encontra "José").</summary>
public static class TextMatch
{
    public static bool Contains(string? haystack, string? needle)
    {
        if (string.IsNullOrEmpty(needle))
            return true;
        if (string.IsNullOrEmpty(haystack))
            return false;

        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            haystack, needle.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
