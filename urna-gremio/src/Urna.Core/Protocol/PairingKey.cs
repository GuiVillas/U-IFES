using System.Security.Cryptography;
using System.Text;

namespace Urna.Core.Protocol;

/// <summary>
/// Chave de pareamento (256 bits) compartilhada entre notebook e urna. Vai para a urna por QR (câmera do tablet)
/// ou, se a câmera falhar, digitada em um código de 56 caracteres com verificação. Nunca trafega pelo ar.
/// </summary>
public static class PairingKey
{
    public const int Length = 32;
    private const string QrPrefix = "URNA1:";
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // Crockford (sem I, L, O, U)

    public static byte[] Generate() => RandomNumberGenerator.GetBytes(Length);

    /// <summary>Código digitável: 14 grupos de 4 caracteres (os 3 últimos bytes são uma verificação contra erro de digitação).</summary>
    public static string ToCode(byte[] key)
    {
        RequireLength(key);
        byte[] check = SHA256.HashData(key);
        byte[] data = new byte[Length + 3];
        key.CopyTo(data, 0);
        Array.Copy(check, 0, data, Length, 3);

        string raw = EncodeBase32(data);
        var sb = new StringBuilder();
        for (int i = 0; i < raw.Length; i += 4)
        {
            if (i > 0)
                sb.Append('-');
            sb.Append(raw, i, 4);
        }

        return sb.ToString();
    }

    /// <summary>Texto do QR: o prefixo identifica o formato e a versão.</summary>
    public static string ToQrPayload(byte[] key) => QrPrefix + ToCode(key).Replace("-", string.Empty);

    /// <summary>Lê o código digitado ou o texto do QR. Aceita espaços, hífens, minúsculas e confusões O/0 e I/L/1.</summary>
    public static bool TryParse(string? text, out byte[] key)
    {
        key = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string value = text.Trim();
        if (value.StartsWith(QrPrefix, StringComparison.OrdinalIgnoreCase))
            value = value[QrPrefix.Length..];

        var clean = new StringBuilder();
        foreach (char c in value)
        {
            if (c is '-' or ' ')
                continue;

            char u = char.ToUpperInvariant(c);
            u = u switch { 'O' => '0', 'I' or 'L' => '1', _ => u };
            if (Alphabet.IndexOf(u) < 0)
                return false;
            clean.Append(u);
        }

        if (clean.Length != (Length + 3) * 8 / 5)
            return false;

        byte[] data = DecodeBase32(clean.ToString());
        byte[] candidate = data[..Length];
        byte[] check = SHA256.HashData(candidate);
        if (!CryptographicOperations.FixedTimeEquals(data.AsSpan(Length, 3), check.AsSpan(0, 3)))
            return false;

        key = candidate;
        return true;
    }

    private static void RequireLength(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != Length)
            throw new ArgumentException($"A chave de pareamento precisa ter {Length} bytes.");
    }

    private static string EncodeBase32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0;
        int bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
            sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static byte[] DecodeBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0;
        int bits = 0;
        foreach (char c in text)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }

            buffer &= (1 << bits) - 1;
        }

        return bytes.ToArray();
    }
}
