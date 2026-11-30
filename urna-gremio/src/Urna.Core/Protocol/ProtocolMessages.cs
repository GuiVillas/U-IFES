using System.Buffers.Binary;

namespace Urna.Core.Protocol;

/// <summary>Situação informada pela urna.</summary>
public enum UrnaState : byte
{
    /// <summary>Ligada mas sem poder receber liberações (sem eleição carregada, em manutenção...).</summary>
    NotReady = 0,

    /// <summary>Pronta: aguardando uma liberação.</summary>
    Idle = 1,

    /// <summary>Há um eleitor liberado votando (ou prestes a votar).</summary>
    Voting = 2,
}

public enum AuthorizeRefusal : byte
{
    None = 0,
    Busy = 1,
    NotReady = 2,
    InvalidTicket = 3,

    /// <summary>Só do lado do notebook: a urna não respondeu a tempo ou a conexão caiu.</summary>
    NoResponse = 100,
}

/// <summary>Mensagem do protocolo entre o notebook e a urna. Nenhuma carrega matrícula ou nome de eleitor.</summary>
public abstract record ProtocolMessage;

/// <summary>Notebook → urna: "qual é a sua situação?".</summary>
public sealed record PingMessage : ProtocolMessage;

/// <summary>Urna → notebook: situação atual.</summary>
public sealed record StatusMessage(UrnaState State) : ProtocolMessage;

/// <summary>Notebook → urna: libera uma votação com um bilhete aleatório de uso único, válido por alguns segundos.</summary>
public sealed record AuthorizeMessage(byte[] TicketId, int ValidSeconds) : ProtocolMessage;

public sealed record AuthorizeAckMessage(byte[] TicketId, bool Accepted, AuthorizeRefusal Reason) : ProtocolMessage;

/// <summary>Notebook → urna: cancela um bilhete.</summary>
public sealed record CancelMessage(byte[] TicketId) : ProtocolMessage;

public sealed record CancelAckMessage(byte[] TicketId, bool WasActive) : ProtocolMessage;

/// <summary>Urna → notebook: o voto desse bilhete foi gravado. O envelope é opaco nesta fase.</summary>
public sealed record VoteDoneMessage(byte[] TicketId, byte[] Envelope) : ProtocolMessage;

public sealed record VoteDoneAckMessage(byte[] TicketId) : ProtocolMessage;

/// <summary>Motivo de a urna não aceitar a configuração.</summary>
public enum ConfigRefusal : byte
{
    None = 0,

    /// <summary>Faltaram pedaços ou o SHA-256 não confere.</summary>
    Incomplete = 1,

    /// <summary>O conteúdo não segue o formato ou as regras.</summary>
    Malformed = 2,

    /// <summary>Há um eleitor votando agora.</summary>
    Busy = 3,

    /// <summary>Só do lado do notebook: a urna não respondeu a tempo ou a conexão caiu.</summary>
    NoResponse = 100,
}

/// <summary>Notebook → urna: vai enviar a configuração da eleição (tamanho total e SHA-256).</summary>
public sealed record ConfigStartMessage(int TotalLength, byte[] Sha256) : ProtocolMessage;

/// <summary>Notebook → urna: um pedaço da configuração, na posição <see cref="Offset"/> (pedaços em ordem, sem lacunas).</summary>
public sealed record ConfigChunkMessage(int Offset, byte[] Data) : ProtocolMessage;

/// <summary>Urna → notebook: resultado do recebimento. <see cref="Fingerprint"/> = SHA-256 da chave pública carregada (zeros se recusou).</summary>
public sealed record ConfigResultMessage(bool Accepted, ConfigRefusal Reason, byte[] Fingerprint) : ProtocolMessage;

/// <summary>Notebook → urna: solicita o envio de todos os votos selados guardados na urna (para apuração).</summary>
public sealed record CollectRequestMessage : ProtocolMessage;

/// <summary>Urna → notebook: um lote de votos selados (cada voto tem 125 bytes), a partir de <see cref="StartIndex"/>.</summary>
public sealed record CollectBatchMessage(int TotalVotes, int StartIndex, IReadOnlyList<byte[]> Envelopes) : ProtocolMessage;

/// <summary>Formato binário das mensagens (ver PROTOCOL.md): 1 byte de tipo + campos fixos. Números em big-endian.</summary>
public static class ProtocolCodec
{
    public const int TicketLength = 16;
    public const int MaxEnvelopeLength = 64 * 1024;
    public const int MaxChunkLength = 32 * 1024;
    public const int HashLength = 32;
    public const int MaxBatchEnvelopes = 200;

    private const byte TPing = 0x01;
    private const byte TStatus = 0x02;
    private const byte TAuthorize = 0x10;
    private const byte TAuthorizeAck = 0x11;
    private const byte TCancel = 0x12;
    private const byte TCancelAck = 0x13;
    private const byte TVoteDone = 0x20;
    private const byte TVoteDoneAck = 0x21;
    private const byte TConfigStart = 0x30;
    private const byte TConfigChunk = 0x31;
    private const byte TConfigResult = 0x32;
    private const byte TCollectRequest = 0x40;
    private const byte TCollectBatch = 0x41;

    public static byte[] Encode(ProtocolMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        switch (message)
        {
            case PingMessage:
                return new[] { TPing };

            case StatusMessage m:
                return new[] { TStatus, (byte)m.State };

            case AuthorizeMessage m:
            {
                RequireTicket(m.TicketId);
                byte[] data = new byte[1 + TicketLength + 4];
                data[0] = TAuthorize;
                m.TicketId.CopyTo(data, 1);
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(1 + TicketLength), m.ValidSeconds);
                return data;
            }

            case AuthorizeAckMessage m:
            {
                RequireTicket(m.TicketId);
                byte[] data = new byte[1 + TicketLength + 2];
                data[0] = TAuthorizeAck;
                m.TicketId.CopyTo(data, 1);
                data[1 + TicketLength] = m.Accepted ? (byte)1 : (byte)0;
                data[2 + TicketLength] = (byte)m.Reason;
                return data;
            }

            case CancelMessage m:
                return WithTicket(TCancel, m.TicketId);

            case CancelAckMessage m:
            {
                RequireTicket(m.TicketId);
                byte[] data = new byte[1 + TicketLength + 1];
                data[0] = TCancelAck;
                m.TicketId.CopyTo(data, 1);
                data[1 + TicketLength] = m.WasActive ? (byte)1 : (byte)0;
                return data;
            }

            case VoteDoneMessage m:
            {
                RequireTicket(m.TicketId);
                if (m.Envelope.Length > MaxEnvelopeLength)
                    throw new ArgumentException("Envelope de voto grande demais.");
                byte[] data = new byte[1 + TicketLength + 4 + m.Envelope.Length];
                data[0] = TVoteDone;
                m.TicketId.CopyTo(data, 1);
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(1 + TicketLength), m.Envelope.Length);
                m.Envelope.CopyTo(data, 1 + TicketLength + 4);
                return data;
            }

            case VoteDoneAckMessage m:
                return WithTicket(TVoteDoneAck, m.TicketId);

            case ConfigStartMessage m:
            {
                RequireHash(m.Sha256);
                byte[] data = new byte[1 + 4 + HashLength];
                data[0] = TConfigStart;
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(1), m.TotalLength);
                m.Sha256.CopyTo(data, 5);
                return data;
            }

            case ConfigChunkMessage m:
            {
                if (m.Data.Length > MaxChunkLength)
                    throw new ArgumentException("Pedaço de configuração grande demais.");
                byte[] data = new byte[1 + 4 + 4 + m.Data.Length];
                data[0] = TConfigChunk;
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(1), m.Offset);
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(5), m.Data.Length);
                m.Data.CopyTo(data, 9);
                return data;
            }

            case ConfigResultMessage m:
            {
                RequireHash(m.Fingerprint);
                byte[] data = new byte[1 + 2 + HashLength];
                data[0] = TConfigResult;
                data[1] = m.Accepted ? (byte)1 : (byte)0;
                data[2] = (byte)m.Reason;
                m.Fingerprint.CopyTo(data, 3);
                return data;
            }

            case CollectRequestMessage:
                return new[] { TCollectRequest };

            case CollectBatchMessage m:
            {
                ArgumentNullException.ThrowIfNull(m.Envelopes);
                if (m.Envelopes.Count > MaxBatchEnvelopes)
                    throw new ArgumentException("Lote de votos grande demais.");
                foreach (byte[] env in m.Envelopes)
                {
                    if (env is null || env.Length != Voting.SealedVote.EnvelopeLength)
                        throw new ArgumentException("Envelope de voto com tamanho inválido.");
                }

                byte[] data = new byte[1 + 12 + m.Envelopes.Count * Voting.SealedVote.EnvelopeLength];
                data[0] = TCollectBatch;
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(1), m.TotalVotes);
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(5), m.StartIndex);
                BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(9), m.Envelopes.Count);
                int at = 13;
                foreach (byte[] env in m.Envelopes)
                {
                    env.CopyTo(data, at);
                    at += Voting.SealedVote.EnvelopeLength;
                }

                return data;
            }

            default:
                throw new ArgumentException("Tipo de mensagem desconhecido.");
        }
    }

    public static ProtocolMessage Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
            throw new InvalidDataException("Mensagem vazia.");

        byte type = data[0];
        ReadOnlySpan<byte> body = data[1..];
        switch (type)
        {
            case TPing:
                Expect(body.Length == 0);
                return new PingMessage();

            case TStatus:
                Expect(body.Length == 1);
                if (body[0] > (byte)UrnaState.Voting)
                    throw new InvalidDataException("Situação de urna desconhecida.");
                return new StatusMessage((UrnaState)body[0]);

            case TAuthorize:
                Expect(body.Length == TicketLength + 4);
                return new AuthorizeMessage(body[..TicketLength].ToArray(),
                    BinaryPrimitives.ReadInt32BigEndian(body[TicketLength..]));

            case TAuthorizeAck:
                Expect(body.Length == TicketLength + 2);
                Expect(body[TicketLength] <= 1);
                return new AuthorizeAckMessage(body[..TicketLength].ToArray(), body[TicketLength] == 1,
                    (AuthorizeRefusal)body[TicketLength + 1]);

            case TCancel:
                Expect(body.Length == TicketLength);
                return new CancelMessage(body.ToArray());

            case TCancelAck:
                Expect(body.Length == TicketLength + 1);
                Expect(body[TicketLength] <= 1);
                return new CancelAckMessage(body[..TicketLength].ToArray(), body[TicketLength] == 1);

            case TVoteDone:
            {
                Expect(body.Length >= TicketLength + 4);
                int length = BinaryPrimitives.ReadInt32BigEndian(body[TicketLength..]);
                Expect(length >= 0 && length <= MaxEnvelopeLength);
                Expect(body.Length == TicketLength + 4 + length);
                return new VoteDoneMessage(body[..TicketLength].ToArray(), body[(TicketLength + 4)..].ToArray());
            }

            case TVoteDoneAck:
                Expect(body.Length == TicketLength);
                return new VoteDoneAckMessage(body.ToArray());

            case TConfigStart:
            {
                Expect(body.Length == 4 + HashLength);
                int total = BinaryPrimitives.ReadInt32BigEndian(body);
                Expect(total > 0 && total <= ElectionConfig.MaxTotalLength);
                return new ConfigStartMessage(total, body[4..].ToArray());
            }

            case TConfigChunk:
            {
                Expect(body.Length >= 8);
                int offset = BinaryPrimitives.ReadInt32BigEndian(body);
                int length = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                Expect(offset >= 0 && length >= 0 && length <= MaxChunkLength);
                Expect(body.Length == 8 + length);
                return new ConfigChunkMessage(offset, body[8..].ToArray());
            }

            case TConfigResult:
                Expect(body.Length == 2 + HashLength);
                Expect(body[0] <= 1);
                return new ConfigResultMessage(body[0] == 1, (ConfigRefusal)body[1], body[2..].ToArray());

            case TCollectRequest:
                Expect(body.Length == 0);
                return new CollectRequestMessage();

            case TCollectBatch:
            {
                Expect(body.Length >= 12);
                int total = BinaryPrimitives.ReadInt32BigEndian(body);
                int start = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                int count = BinaryPrimitives.ReadInt32BigEndian(body[8..]);
                Expect(total >= 0 && start >= 0 && count >= 0 && count <= MaxBatchEnvelopes);
                Expect(body.Length == 12 + count * Voting.SealedVote.EnvelopeLength);
                var envelopes = new List<byte[]>(count);
                int at = 12;
                for (int i = 0; i < count; i++)
                {
                    envelopes.Add(body.Slice(at, Voting.SealedVote.EnvelopeLength).ToArray());
                    at += Voting.SealedVote.EnvelopeLength;
                }

                return new CollectBatchMessage(total, start, envelopes);
            }

            default:
                throw new InvalidDataException($"Tipo de mensagem desconhecido: 0x{type:X2}.");
        }
    }

    private static byte[] WithTicket(byte type, byte[] ticket)
    {
        RequireTicket(ticket);
        byte[] data = new byte[1 + TicketLength];
        data[0] = type;
        ticket.CopyTo(data, 1);
        return data;
    }

    private static void RequireHash(byte[] hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (hash.Length != HashLength)
            throw new ArgumentException($"O resumo precisa ter {HashLength} bytes.");
    }

    private static void RequireTicket(byte[] ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (ticket.Length != TicketLength)
            throw new ArgumentException($"O bilhete precisa ter {TicketLength} bytes.");
    }

    private static void Expect(bool condition)
    {
        if (!condition)
            throw new InvalidDataException("Mensagem malformada.");
    }
}
