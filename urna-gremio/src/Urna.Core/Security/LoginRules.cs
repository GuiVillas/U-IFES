namespace Urna.Core.Security;

/// <summary>Regras de login: 3 a 32 caracteres entre letras sem acento, números, ponto, hífen e sublinhado.</summary>
public static class LoginRules
{
    public const int MinLength = 3;
    public const int MaxLength = 32;

    public static bool TryNormalize(string? login, out string normalized)
    {
        normalized = string.Empty;
        if (login is null)
            return false;

        string candidate = login.Trim().ToLowerInvariant();
        if (candidate.Length < MinLength || candidate.Length > MaxLength)
            return false;

        foreach (char c in candidate)
        {
            bool allowed = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
            if (!allowed)
                return false;
        }

        normalized = candidate;
        return true;
    }

    /// <summary>Normaliza (minúsculas, sem espaços nas pontas) ou lança <see cref="ArgumentException"/>.</summary>
    public static string Normalize(string? login)
    {
        if (TryNormalize(login, out string normalized))
            return normalized;

        throw new ArgumentException(
            "Login inválido: use de 3 a 32 caracteres entre letras sem acento, números, ponto, hífen e sublinhado.");
    }
}
