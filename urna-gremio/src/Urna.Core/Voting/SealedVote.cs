using System.Security.Cryptography;
using System.Text;

namespace Urna.Core.Voting;

public enum VoteKind : byte
{
    /// <summary>Voto numa chapa (com o número dela).</summary>
    Slate = 1,

    /// <summary>Voto em branco (oposição a todas as chapas).</summary>
    Blank = 2,

    /// <summary>Voto nulo (número que não existe): cancela o voto.</summary>
    Null = 3,
}

/// <summary>O que o eleitor escolheu. <see cref="Number"/> só existe para voto em chapa.</summary>
public sealed record VoteChoice(VoteKind Kind, string Number = "")
{
    public static VoteChoice ForSlate(string number) => new(VoteKind.Slate, number);

    public static VoteChoice BlankVote { get; } = new(VoteKind.Blank);

    public static VoteChoice NullVote { get; } = new(VoteKind.Null);
}

/// <summary>
/// Voto selado: só quem tem a chave privada da eleição (as duas senhas dos masters) consegue abrir. A urna só tem a pública.
/// Formato (125 bytes, sempre o mesmo tamanho; ver PROTOCOL.md):
/// versão (1) | chave pública temporária (64) | nonce (12) | texto cifrado (32) | tag AES-GCM (16).
/// Cifra: ECDH P-256 (temporária × pública da eleição) → HKDF-SHA256 → AES-256-GCM.
/// </summary>
public static class SealedVote
{
    public const byte Version = 1;
    public const int PublicKeyLength = 64;
    public const int PrivateKeyLength = 32;
    public const int NonceLength = 12;
    public const int TagLength = 16;
    public const int PlainLength = 32;
    public const int PaddingLength = PlainLength - 9;
    public const int MaxNumberDigits = 6;
    public const int EnvelopeLength = 1 + PublicKeyLength + NonceLength + PlainLength + TagLength;

    private static readonly byte[] KeyInfo = Encoding.ASCII.GetBytes("urna1 vote");

    /// <summary>SHA-256 da chave pública: identifica a eleição dentro do voto (como sal e dado autenticado).</summary>
    public static byte[] Fingerprint(byte[] electionPublicKey)
    {
        RequirePublicKey(electionPublicKey);
        return SHA256.HashData(electionPublicKey);
    }

    /// <summary>Impressão digital curta para conferir a olho (ex.: <c>CA5F-3015-4A8F-7C61</c>).</summary>
    public static string ShortFingerprint(byte[] electionPublicKey)
    {
        string hex = Convert.ToHexString(Fingerprint(electionPublicKey))[..16];
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    /// <summary>Sela o voto com a chave pública da eleição (chave temporária, nonce e enchimento aleatórios).</summary>
    public static byte[] Seal(VoteChoice choice, byte[] electionPublicKey)
    {
        RequirePublicKey(electionPublicKey);
        using ECDiffieHellman ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return SealCore(choice, electionPublicKey, ephemeral, ExportPublic(ephemeral),
            RandomNumberGenerator.GetBytes(NonceLength), RandomNumberGenerator.GetBytes(PaddingLength));
    }

    /// <summary>Mesma coisa com tudo fixo, só para os vetores de teste (o port em Kotlin confere o mesmo resultado).</summary>
    public static byte[] SealDeterministic(
        VoteChoice choice, byte[] electionPublicKey,
        byte[] ephemeralPrivate, byte[] ephemeralPublic, byte[] nonce, byte[] padding)
    {
        RequirePublicKey(electionPublicKey);
        if (nonce.Length != NonceLength || padding.Length != PaddingLength)
            throw new ArgumentException("Nonce ou enchimento com tamanho errado.");

        using ECDiffieHellman ephemeral = ImportPrivate(ephemeralPrivate, ephemeralPublic);
        return SealCore(choice, electionPublicKey, ephemeral, ephemeralPublic, nonce, padding);
    }

    /// <summary>Abre um voto selado. Lança <see cref="InvalidDataException"/> se estiver adulterado ou for de outra eleição.</summary>
    public static VoteChoice Open(byte[] envelope, byte[] electionPrivateKey, byte[] electionPublicKey)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(electionPrivateKey);
        RequirePublicKey(electionPublicKey);
        if (envelope.Length != EnvelopeLength || envelope[0] != Version)
            throw new InvalidDataException("Voto selado em formato desconhecido.");

        byte[] fingerprint = Fingerprint(electionPublicKey);
        byte[] ephemeralPublic = envelope[1..(1 + PublicKeyLength)];
        byte[] plain = new byte[PlainLength];
        try
        {
            using ECDiffieHellman election = ImportPrivate(electionPrivateKey, electionPublicKey);
            using ECDiffieHellman peer = ImportPublic(ephemeralPublic);
            byte[] shared = election.DeriveRawSecretAgreement(peer.PublicKey);
            byte[] key = DeriveKey(shared, fingerprint, ephemeralPublic);
            CryptographicOperations.ZeroMemory(shared);

            int at = 1 + PublicKeyLength;
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(
                envelope.AsSpan(at, NonceLength),
                envelope.AsSpan(at + NonceLength, PlainLength),
                envelope.AsSpan(at + NonceLength + PlainLength, TagLength),
                plain,
                Aad(envelope.AsSpan(0, 1 + PublicKeyLength), fingerprint));
            CryptographicOperations.ZeroMemory(key);
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException("Voto selado adulterado ou de outra eleição.");
        }

        return ParsePlain(plain);
    }

    // ---------------------------------------------------------------------------------------------

    private static byte[] SealCore(
        VoteChoice choice, byte[] electionPublicKey, ECDiffieHellman ephemeral, byte[] ephemeralPublic,
        byte[] nonce, byte[] padding)
    {
        byte[] plain = BuildPlain(choice, padding);
        byte[] fingerprint = SHA256.HashData(electionPublicKey);

        using ECDiffieHellman election = ImportPublic(electionPublicKey);
        byte[] shared = ephemeral.DeriveRawSecretAgreement(election.PublicKey);
        byte[] key = DeriveKey(shared, fingerprint, ephemeralPublic);
        CryptographicOperations.ZeroMemory(shared);

        byte[] envelope = new byte[EnvelopeLength];
        envelope[0] = Version;
        ephemeralPublic.CopyTo(envelope, 1);
        int at = 1 + PublicKeyLength;
        nonce.CopyTo(envelope, at);

        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(nonce, plain,
            envelope.AsSpan(at + NonceLength, PlainLength),
            envelope.AsSpan(at + NonceLength + PlainLength, TagLength),
            Aad(envelope.AsSpan(0, 1 + PublicKeyLength), fingerprint));

        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(plain);
        return envelope;
    }

    /// <summary>[0]=versão, [1]=tipo, [2]=quantidade de dígitos, [3..9)=dígitos ASCII (zeros no resto), [9..32)=enchimento.</summary>
    private static byte[] BuildPlain(VoteChoice choice, byte[] padding)
    {
        ArgumentNullException.ThrowIfNull(choice);
        string number = choice.Number ?? string.Empty;
        if (choice.Kind == VoteKind.Slate)
        {
            if (number.Length < 1 || number.Length > MaxNumberDigits || !number.All(c => c is >= '0' and <= '9'))
                throw new ArgumentException("Número de chapa inválido para o voto.");
        }
        else if (choice.Kind is VoteKind.Blank or VoteKind.Null)
        {
            if (number.Length != 0)
                throw new ArgumentException("Voto em branco ou nulo não leva número.");
        }
        else
        {
            throw new ArgumentException("Tipo de voto desconhecido.");
        }

        byte[] plain = new byte[PlainLength];
        plain[0] = Version;
        plain[1] = (byte)choice.Kind;
        plain[2] = (byte)number.Length;
        Encoding.ASCII.GetBytes(number).CopyTo(plain, 3);
        padding.CopyTo(plain, 9);
        return plain;
    }

    private static VoteChoice ParsePlain(byte[] plain)
    {
        if (plain[0] != Version)
            throw new InvalidDataException("Versão do voto desconhecida.");

        var kind = (VoteKind)plain[1];
        int length = plain[2];
        if (kind is not (VoteKind.Slate or VoteKind.Blank or VoteKind.Null) || length > MaxNumberDigits)
            throw new InvalidDataException("Voto malformado.");
        if ((kind == VoteKind.Slate) != (length > 0))
            throw new InvalidDataException("Voto malformado.");

        for (int i = 0; i < MaxNumberDigits; i++)
        {
            byte b = plain[3 + i];
            bool ok = i < length ? b is >= (byte)'0' and <= (byte)'9' : b == 0;
            if (!ok)
                throw new InvalidDataException("Voto malformado.");
        }

        return new VoteChoice(kind, Encoding.ASCII.GetString(plain, 3, length));
    }

    private static byte[] DeriveKey(byte[] shared, byte[] fingerprint, byte[] ephemeralPublic) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, fingerprint, Concat(KeyInfo, ephemeralPublic));

    private static byte[] Aad(ReadOnlySpan<byte> header, byte[] fingerprint) => Concat(header.ToArray(), fingerprint);

    private static byte[] Concat(byte[] a, byte[] b)
    {
        byte[] result = new byte[a.Length + b.Length];
        a.CopyTo(result, 0);
        b.CopyTo(result, a.Length);
        return result;
    }

    private static void RequirePublicKey(byte[] key)
    {
        if (key is null || key.Length != PublicKeyLength)
            throw new ArgumentException($"A chave pública da eleição precisa ter {PublicKeyLength} bytes.");
    }

    internal static byte[] ExportPublic(ECDiffieHellman key)
    {
        ECParameters parameters = key.ExportParameters(false);
        byte[] result = new byte[PublicKeyLength];
        parameters.Q.X!.CopyTo(result, 0);
        parameters.Q.Y!.CopyTo(result, 32);
        return result;
    }

    private static ECDiffieHellman ImportPublic(byte[] publicKey) =>
        ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = publicKey[..32], Y = publicKey[32..] },
        });

    private static ECDiffieHellman ImportPrivate(byte[] privateKey, byte[] publicKey)
    {
        RequirePublicKey(publicKey);
        if (privateKey.Length != PrivateKeyLength)
            throw new ArgumentException($"A chave privada precisa ter {PrivateKeyLength} bytes.");

        return ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = privateKey,
            Q = new ECPoint { X = publicKey[..32], Y = publicKey[32..] },
        });
    }

    /// <summary>Par novo de chaves da eleição: privada (32 bytes) e pública (64 bytes, X||Y).</summary>
    internal static (byte[] Private, byte[] Public) GenerateKeyPair()
    {
        using ECDiffieHellman key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        ECParameters parameters = key.ExportParameters(true);
        return (parameters.D!, ExportPublic(key));
    }
}
