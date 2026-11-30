using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Urna.Core.Protocol;

public enum ChannelRole
{
    /// <summary>Quem inicia a conversa (o notebook).</summary>
    Initiator,

    /// <summary>Quem responde (a urna).</summary>
    Responder,
}

/// <summary>
/// Canal seguro sobre um <see cref="IFrameTransport"/>. Formato completo em PROTOCOL.md.
/// <list type="bullet">
/// <item>Aperto de mão: ECDH P-256 com chaves temporárias, cada lado provando que conhece a chave de pareamento (HMAC-SHA256).</item>
/// <item>Chaves da sessão: HKDF-SHA256 (sal = chave de pareamento, contexto = resumo do aperto de mão), uma por direção.</item>
/// <item>Mensagens: AES-256-GCM com contador de 64 bits como nonce; o contador precisa ser exatamente o esperado (sem repetição nem salto).</item>
/// </list>
/// </summary>
public sealed class SecureChannel : IDisposable
{
    public const byte Version = 1;
    public const int MaxFrameLength = 70 * 1024;

    private const int PublicKeyLength = 64;
    private const int NonceLength = 16;
    private const int MacLength = 32;
    private const int TagLength = 16;
    private const int CounterLength = 8;
    private const byte HelloInitiator = 0x48; // 'H'
    private const byte HelloResponder = 0x52; // 'R'

    private readonly IFrameTransport _transport;
    private readonly byte[] _sendKey;
    private readonly byte[] _receiveKey;
    private readonly AesGcm _sendAes;
    private readonly AesGcm _receiveAes;
    private readonly object _sendLock = new();
    private ulong _sendCounter;
    private ulong _receiveCounter;

    private SecureChannel(IFrameTransport transport, byte[] sendKey, byte[] receiveKey)
    {
        _transport = transport;
        _sendKey = sendKey;
        _receiveKey = receiveKey;
        _sendAes = new AesGcm(sendKey, TagLength);
        _receiveAes = new AesGcm(receiveKey, TagLength);
    }

    /// <summary>Faz o aperto de mão. Lança <see cref="ProtocolException"/> se a outra ponta não souber a chave de pareamento.</summary>
    public static SecureChannel Establish(IFrameTransport transport, byte[] pairingKey, ChannelRole role, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (pairingKey is null || pairingKey.Length != PairingKey.Length)
            throw new ArgumentException($"A chave de pareamento precisa ter {PairingKey.Length} bytes.");

        byte[] authKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, pairingKey, 32, null, Encoding.ASCII.GetBytes("urna1 auth"));
        using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] myPublic = ExportPublic(ecdh);
        byte[] myNonce = RandomNumberGenerator.GetBytes(NonceLength);

        try
        {
            byte[] helloInitiator;
            byte[] helloResponder;
            byte[] peerPublic;

            if (role == ChannelRole.Initiator)
            {
                helloInitiator = BuildHello(HelloInitiator, myPublic, myNonce, authKey, Array.Empty<byte>());
                transport.Send(helloInitiator);

                helloResponder = ReceiveFrame(transport, timeout, "A urna não respondeu ao aperto de mão.");
                peerPublic = ParseHello(helloResponder, HelloResponder, authKey, helloInitiator);
            }
            else
            {
                helloInitiator = ReceiveFrame(transport, timeout, "O notebook não iniciou o aperto de mão.");
                peerPublic = ParseHello(helloInitiator, HelloInitiator, authKey, Array.Empty<byte>());

                helloResponder = BuildHello(HelloResponder, myPublic, myNonce, authKey, helloInitiator);
                transport.Send(helloResponder);
            }

            byte[] shared;
            try
            {
                using ECDiffieHellman peer = ImportPublic(peerPublic);
                shared = ecdh.DeriveRawSecretAgreement(peer.PublicKey);
            }
            catch (CryptographicException)
            {
                throw new ProtocolException("Chave pública inválida na outra ponta.");
            }

            byte[] transcript = SHA256.HashData(Concat(helloInitiator, helloResponder));
            byte[] info = Concat(Encoding.ASCII.GetBytes("urna1 keys"), transcript);
            byte[] keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 64, pairingKey, info);
            CryptographicOperations.ZeroMemory(shared);

            byte[] initiatorToResponder = keys[..32];
            byte[] responderToInitiator = keys[32..];
            CryptographicOperations.ZeroMemory(keys);

            return role == ChannelRole.Initiator
                ? new SecureChannel(transport, initiatorToResponder, responderToInitiator)
                : new SecureChannel(transport, responderToInitiator, initiatorToResponder);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(authKey);
        }
    }

    public void Send(ProtocolMessage message)
    {
        byte[] plain = ProtocolCodec.Encode(message);
        lock (_sendLock)
        {
            byte[] frame = new byte[CounterLength + plain.Length + TagLength];
            BinaryPrimitives.WriteUInt64BigEndian(frame, _sendCounter);

            Span<byte> nonce = stackalloc byte[12];
            BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], _sendCounter);

            _sendAes.Encrypt(nonce, plain,
                frame.AsSpan(CounterLength, plain.Length),
                frame.AsSpan(CounterLength + plain.Length, TagLength),
                frame.AsSpan(0, CounterLength));

            _sendCounter++;
            _transport.Send(frame);
        }
    }

    /// <summary>Espera uma mensagem. Devolve <c>null</c> se o tempo acabar. Lança <see cref="ProtocolException"/> se algo estiver errado.</summary>
    public ProtocolMessage? Receive(TimeSpan timeout)
    {
        byte[]? frame = _transport.Receive(timeout);
        if (frame is null)
            return null;

        if (frame.Length < CounterLength + 1 + TagLength || frame.Length > MaxFrameLength)
            throw new ProtocolException("Quadro com tamanho inválido.");

        ulong counter = BinaryPrimitives.ReadUInt64BigEndian(frame);
        if (counter != _receiveCounter)
            throw new ProtocolException("Mensagem repetida, fora de ordem ou perdida.");

        int cipherLength = frame.Length - CounterLength - TagLength;
        byte[] plain = new byte[cipherLength];
        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], counter);

        try
        {
            _receiveAes.Decrypt(nonce,
                frame.AsSpan(CounterLength, cipherLength),
                frame.AsSpan(CounterLength + cipherLength, TagLength),
                plain,
                frame.AsSpan(0, CounterLength));
        }
        catch (CryptographicException)
        {
            throw new ProtocolException("Mensagem adulterada ou de outra sessão.");
        }

        _receiveCounter++;
        try
        {
            return ProtocolCodec.Decode(plain);
        }
        catch (InvalidDataException ex)
        {
            throw new ProtocolException(ex.Message);
        }
    }

    public void Dispose()
    {
        _sendAes.Dispose();
        _receiveAes.Dispose();
        CryptographicOperations.ZeroMemory(_sendKey);
        CryptographicOperations.ZeroMemory(_receiveKey);
        _transport.Dispose();
    }

    // ---------------------------------------------------------------------------------------------

    private static byte[] ReceiveFrame(IFrameTransport transport, TimeSpan timeout, string timeoutMessage)
    {
        byte[]? frame = transport.Receive(timeout);
        return frame ?? throw new ProtocolException(timeoutMessage);
    }

    /// <summary>Hello = tipo(1) + versão(1) + chave pública(64) + nonce(16) + MAC(32).</summary>
    private static byte[] BuildHello(byte type, byte[] publicKey, byte[] nonce, byte[] authKey, byte[] binding)
    {
        byte[] body = new byte[2 + PublicKeyLength + NonceLength];
        body[0] = type;
        body[1] = Version;
        publicKey.CopyTo(body, 2);
        nonce.CopyTo(body, 2 + PublicKeyLength);

        byte[] mac = HMACSHA256.HashData(authKey, Concat(body, binding));
        return Concat(body, mac);
    }

    private static byte[] ParseHello(byte[] frame, byte expectedType, byte[] authKey, byte[] binding)
    {
        int bodyLength = 2 + PublicKeyLength + NonceLength;
        if (frame.Length != bodyLength + MacLength || frame[0] != expectedType)
            throw new ProtocolException("Aperto de mão malformado.");
        if (frame[1] != Version)
            throw new ProtocolException("Versão do protocolo incompatível.");

        byte[] body = frame[..bodyLength];
        byte[] expected = HMACSHA256.HashData(authKey, Concat(body, binding));
        if (!CryptographicOperations.FixedTimeEquals(expected, frame.AsSpan(bodyLength, MacLength)))
            throw new ProtocolException("Chave de pareamento diferente: a outra ponta não é a urna pareada.");

        return frame[2..(2 + PublicKeyLength)];
    }

    private static byte[] ExportPublic(ECDiffieHellman ecdh)
    {
        ECParameters p = ecdh.ExportParameters(false);
        byte[] result = new byte[PublicKeyLength];
        PadLeft(p.Q.X!, result.AsSpan(0, 32));
        PadLeft(p.Q.Y!, result.AsSpan(32, 32));
        return result;
    }

    private static ECDiffieHellman ImportPublic(byte[] publicKey)
    {
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = publicKey[..32], Y = publicKey[32..] },
        };
        return ECDiffieHellman.Create(parameters);
    }

    private static void PadLeft(byte[] value, Span<byte> destination)
    {
        destination.Clear();
        value.CopyTo(destination[(destination.Length - value.Length)..]);
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        byte[] result = new byte[a.Length + b.Length];
        a.CopyTo(result, 0);
        b.CopyTo(result, a.Length);
        return result;
    }
}
