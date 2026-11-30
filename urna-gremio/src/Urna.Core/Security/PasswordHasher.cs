using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Urna.Core.Security;

/// <summary>
/// Hash de senhas com Argon2id. Formato guardado (uma string):
/// <c>argon2id$m=65536,t=3,p=2$&lt;salt base64&gt;$&lt;hash base64&gt;</c>
/// </summary>
public static class PasswordHasher
{
    private const string Prefix = "argon2id";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>Gera o hash de uma senha com salt aleatório.</summary>
    public static string Hash(string password, KdfParams? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(password);
        parameters ??= KdfParams.Default;

        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = DeriveRaw(password, salt, parameters, HashBytes);
        try
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"{Prefix}$m={parameters.MemoryKb},t={parameters.Iterations},p={parameters.Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    /// <summary>Confere uma senha contra um hash guardado. Retorna false para qualquer formato inválido.</summary>
    public static bool Verify(string password, string? encoded)
    {
        ArgumentNullException.ThrowIfNull(password);

        // Senha vazia nunca confere (e o Argon2 da biblioteca não aceita senha vazia).
        if (password.Length == 0)
            return false;

        if (!TryParse(encoded, out KdfParams parameters, out byte[] salt, out byte[] expected))
            return false;

        byte[] actual = DeriveRaw(password, salt, parameters, expected.Length);
        try
        {
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actual);
        }
    }

    /// <summary>Argon2id bruto. A senha é normalizada (Unicode NFC) e convertida em UTF-8.</summary>
    internal static byte[] DeriveRaw(string password, byte[] salt, KdfParams parameters, int length)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentNullException.ThrowIfNull(parameters);
        parameters.Validate();

        byte[] passwordBytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        try
        {
            var argon = new Argon2id(passwordBytes)
            {
                Salt = salt,
                DegreeOfParallelism = parameters.Parallelism,
                MemorySize = parameters.MemoryKb,
                Iterations = parameters.Iterations,
            };
            try
            {
                return argon.GetBytes(length);
            }
            finally
            {
                // Descarta se o tipo implementar IDisposable (sem depender disso para compilar).
                (argon as object as IDisposable)?.Dispose();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static bool TryParse(string? encoded, out KdfParams parameters, out byte[] salt, out byte[] hash)
    {
        parameters = KdfParams.Default;
        salt = [];
        hash = [];

        if (string.IsNullOrEmpty(encoded))
            return false;

        string[] parts = encoded.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix)
            return false;

        string[] kv = parts[1].Split(',');
        if (kv.Length != 3)
            return false;

        if (!TryGetInt(kv[0], "m", out int memory) ||
            !TryGetInt(kv[1], "t", out int iterations) ||
            !TryGetInt(kv[2], "p", out int parallelism))
            return false;

        try
        {
            salt = Convert.FromBase64String(parts[2]);
            hash = Convert.FromBase64String(parts[3]);
            parameters = new KdfParams(memory, iterations, parallelism);
            parameters.Validate();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return false;
        }

        return salt.Length >= 8 && hash.Length is >= 16 and <= 64;
    }

    private static bool TryGetInt(string text, string key, out int value)
    {
        value = 0;
        string prefix = key + "=";
        return text.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
