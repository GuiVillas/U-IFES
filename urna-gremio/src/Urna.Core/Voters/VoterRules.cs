namespace Urna.Core.Voters;

/// <summary>Regras de validação dos dados de um eleitor.</summary>
public static class VoterRules
{
    public const int MinRegistrationLength = 3;
    public const int MaxRegistrationLength = 30;
    public const int MaxNameLength = 100;
    public const int MaxTurmaLength = 30;
    public const int MaxJustificationLength = 300;
    public const int MaxExtraColumns = 20;
    public const int MaxExtraKeyLength = 50;
    public const int MaxExtraValueLength = 200;

    /// <summary>
    /// Matrícula: 3 a 30 caracteres entre letras sem acento, números e os símbolos <c>- . _ /</c>.
    /// É guardada em MAIÚSCULAS e sem espaços nas pontas, então "12341qwwer1234" e "12341QWWER1234" são a mesma.
    /// </summary>
    public static bool TryNormalizeRegistration(string? input, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;

        string value = (input ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            error = "Matrícula vazia.";
            return false;
        }

        if (value.Length < MinRegistrationLength || value.Length > MaxRegistrationLength)
        {
            error = $"A matrícula deve ter de {MinRegistrationLength} a {MaxRegistrationLength} caracteres.";
            return false;
        }

        foreach (char c in value)
        {
            bool allowed = char.IsAsciiLetterOrDigit(c) || c == '-' || c == '.' || c == '_' || c == '/';
            if (!allowed)
            {
                error = "A matrícula só pode ter letras sem acento, números e os símbolos - . _ /";
                return false;
            }
        }

        normalized = value.ToUpperInvariant();
        return true;
    }

    /// <summary>Normaliza a matrícula ou lança <see cref="ArgumentException"/> com o motivo.</summary>
    public static string NormalizeRegistration(string? input)
    {
        if (TryNormalizeRegistration(input, out string normalized, out string error))
            return normalized;

        throw new ArgumentException(error);
    }

    public static string? NormalizeName(string? name) =>
        NormalizeOptional(name, MaxNameLength, "O nome");

    public static string? NormalizeTurma(string? turma) =>
        NormalizeOptional(turma, MaxTurmaLength, "A turma");

    public static string? NormalizeJustification(string? text) =>
        NormalizeOptional(text, MaxJustificationLength, "A justificativa");

    private static string? NormalizeOptional(string? value, int maxLength, string label)
    {
        string trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return null;
        if (trimmed.Length > maxLength)
            throw new ArgumentException($"{label} pode ter no máximo {maxLength} caracteres.");
        return trimmed;
    }
}
