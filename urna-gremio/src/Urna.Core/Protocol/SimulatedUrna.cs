using System.Security.Cryptography;
using Urna.Core.Voting;

namespace Urna.Core.Protocol;

/// <summary>
/// Urna de mentira, só para desenvolvimento e testes: fala o mesmo protocolo que a urna real (Fase 4) falará.
/// Aceita uma liberação por vez e só "vota" quando alguém chama <see cref="CastVote"/>.
/// </summary>
public sealed class SimulatedUrna : IDisposable
{
    private static readonly TimeSpan ReceiveSlice = TimeSpan.FromMilliseconds(250);

    private readonly IFrameTransport _transport;
    private readonly byte[] _pairingKey;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private SecureChannel? _channel;
    private Thread? _thread;
    private volatile bool _disposed;
    private bool _ready = true;
    private bool _connected;
    private byte[]? _ticket;
    private DateTimeOffset _expiresAt;
    private int _votesCast;
    private readonly bool _requireConfig;
    private readonly List<byte[]> _sealedVotes = new();
    private ElectionConfig? _config;
    private byte[]? _incoming;
    private int _incomingReceived;
    private byte[] _incomingHash = Array.Empty<byte>();

    /// <param name="requireConfig">Se verdadeiro, a urna só fica pronta depois de receber a configuração da eleição (como a urna real).</param>
    public SimulatedUrna(
        IFrameTransport transport, byte[] pairingKey, Func<DateTimeOffset>? clock = null, bool requireConfig = false)
    {
        _requireConfig = requireConfig;
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _pairingKey = pairingKey ?? throw new ArgumentNullException(nameof(pairingKey));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Algo mudou (conexão, liberação, voto). Disparado em thread de segundo plano.</summary>
    public event Action? Changed;

    public bool IsConnected
    {
        get { lock (_lock) return _connected; }
    }

    /// <summary>Se desligada, a urna responde "não pronta" e recusa liberações.</summary>
    public bool Ready
    {
        get { lock (_lock) return _ready; }
        set
        {
            lock (_lock)
                _ready = value;
            SendStatus();
            RaiseChanged();
        }
    }

    /// <summary>Bilhete ativo (há um eleitor liberado), ou <c>null</c>.</summary>
    public byte[]? ActiveTicket
    {
        get
        {
            lock (_lock)
            {
                ExpireIfNeeded();
                return _ticket is null ? null : (byte[])_ticket.Clone();
            }
        }
    }

    public DateTimeOffset ExpiresAt
    {
        get { lock (_lock) return _expiresAt; }
    }

    public int VotesCast
    {
        get { lock (_lock) return _votesCast; }
    }

    /// <summary>Configuração da eleição recebida do notebook, ou <c>null</c>.</summary>
    public ElectionConfig? Config
    {
        get { lock (_lock) return _config; }
    }

    /// <summary>Votos selados guardados na urna (cópia).</summary>
    public IReadOnlyList<byte[]> SealedVotes
    {
        get { lock (_lock) return _sealedVotes.Select(v => (byte[])v.Clone()).ToList(); }
    }

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "SimulatedUrna" };
        _thread.Start();
    }

    /// <summary>
    /// O eleitor votou: com configuração carregada, sela o voto (padrão: branco) e guarda na urna; avisa o notebook só com o
    /// bilhete (o voto nunca vai junto). Devolve <c>false</c> se não há liberação válida.
    /// </summary>
    public bool CastVote(VoteChoice? choice = null)
    {
        byte[] ticket;
        SecureChannel? channel;
        lock (_lock)
        {
            ExpireIfNeeded();
            if (_ticket is null || _channel is null)
                return false;

            ticket = _ticket;
            _ticket = null;
            _votesCast++;
            channel = _channel;
            if (_config is not null)
                _sealedVotes.Add(SealedVote.Seal(choice ?? VoteChoice.BlankVote, _config.PublicKey));
        }

        try
        {
            channel.Send(new VoteDoneMessage(ticket, Array.Empty<byte>()));
            SendStatus();
        }
        catch (TransportClosedException)
        {
        }

        RaiseChanged();
        return true;
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock)
        {
            _channel?.Dispose();
            _channel = null;
            _connected = false;
        }

        _transport.Dispose();
        RaiseChanged();
    }

    // ---------------------------------------------------------------------------------------------

    private void Run()
    {
        SecureChannel channel;
        try
        {
            channel = SecureChannel.Establish(_transport, _pairingKey, ChannelRole.Responder, TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is ProtocolException or TransportClosedException)
        {
            return;
        }

        lock (_lock)
        {
            _channel = channel;
            _connected = true;
        }

        RaiseChanged();

        while (!_disposed)
        {
            ProtocolMessage? message;
            try
            {
                message = channel.Receive(ReceiveSlice);
            }
            catch (Exception ex) when (ex is TransportClosedException or ProtocolException or ObjectDisposedException)
            {
                break;
            }

            if (message is null)
                continue;

            try
            {
                Handle(channel, message);
            }
            catch (TransportClosedException)
            {
                break;
            }
        }

        lock (_lock)
        {
            _connected = false;
            _ticket = null;
        }

        RaiseChanged();
    }

    private void Handle(SecureChannel channel, ProtocolMessage message)
    {
        switch (message)
        {
            case PingMessage:
                channel.Send(new StatusMessage(CurrentState()));
                break;

            case AuthorizeMessage auth:
            {
                AuthorizeAckMessage ack;
                lock (_lock)
                {
                    ExpireIfNeeded();
                    if (!IsReady())
                    {
                        ack = new AuthorizeAckMessage(auth.TicketId, false, AuthorizeRefusal.NotReady);
                    }
                    else if (_ticket is not null)
                    {
                        ack = new AuthorizeAckMessage(auth.TicketId, false, AuthorizeRefusal.Busy);
                    }
                    else if (auth.ValidSeconds <= 0)
                    {
                        ack = new AuthorizeAckMessage(auth.TicketId, false, AuthorizeRefusal.InvalidTicket);
                    }
                    else
                    {
                        _ticket = auth.TicketId;
                        _expiresAt = _clock().AddSeconds(auth.ValidSeconds);
                        ack = new AuthorizeAckMessage(auth.TicketId, true, AuthorizeRefusal.None);
                    }
                }

                channel.Send(ack);
                channel.Send(new StatusMessage(CurrentState()));
                RaiseChanged();
                break;
            }

            case ConfigStartMessage start:
                HandleConfigStart(channel, start);
                break;

            case ConfigChunkMessage chunk:
                HandleConfigChunk(channel, chunk);
                break;

            case CancelMessage cancel:
            {
                bool wasActive;
                lock (_lock)
                {
                    wasActive = _ticket is not null && _ticket.AsSpan().SequenceEqual(cancel.TicketId);
                    if (wasActive)
                        _ticket = null;
                }

                channel.Send(new CancelAckMessage(cancel.TicketId, wasActive));
                channel.Send(new StatusMessage(CurrentState()));
                RaiseChanged();
                break;
            }

            case CollectRequestMessage:
                HandleCollect(channel);
                break;
        }
    }

    private void HandleCollect(SecureChannel channel)
    {
        List<byte[]> votes;
        lock (_lock)
        {
            // Embaralha ao enviar para nunca vazar a ordem de votação.
            votes = _sealedVotes.Select(v => (byte[])v.Clone()).ToList();
        }

        for (int i = votes.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (votes[i], votes[j]) = (votes[j], votes[i]);
        }

        if (votes.Count == 0)
        {
            channel.Send(new CollectBatchMessage(0, 0, Array.Empty<byte[]>()));
            return;
        }

        for (int offset = 0; offset < votes.Count; offset += ProtocolCodec.MaxBatchEnvelopes)
        {
            int count = Math.Min(ProtocolCodec.MaxBatchEnvelopes, votes.Count - offset);
            channel.Send(new CollectBatchMessage(votes.Count, offset, votes.GetRange(offset, count)));
        }
    }

    private bool IsReady() => _ready && (!_requireConfig || _config is not null);

    private void HandleConfigStart(SecureChannel channel, ConfigStartMessage start)
    {
        bool busy;
        lock (_lock)
        {
            ExpireIfNeeded();
            busy = _ticket is not null;
            if (!busy)
            {
                _incoming = new byte[start.TotalLength];
                _incomingReceived = 0;
                _incomingHash = start.Sha256;
            }
        }

        if (busy)
            channel.Send(new ConfigResultMessage(false, ConfigRefusal.Busy, new byte[ProtocolCodec.HashLength]));
    }

    private void HandleConfigChunk(SecureChannel channel, ConfigChunkMessage chunk)
    {
        ConfigResultMessage? result = null;
        lock (_lock)
        {
            if (_incoming is null)
                return;

            if (chunk.Offset != _incomingReceived || chunk.Offset + chunk.Data.Length > _incoming.Length)
            {
                _incoming = null;
                result = new ConfigResultMessage(false, ConfigRefusal.Incomplete, new byte[ProtocolCodec.HashLength]);
            }
            else
            {
                chunk.Data.CopyTo(_incoming, chunk.Offset);
                _incomingReceived += chunk.Data.Length;
                if (_incomingReceived == _incoming.Length)
                {
                    byte[] blob = _incoming;
                    _incoming = null;
                    result = Accept(blob);
                }
            }
        }

        if (result is null)
            return;

        channel.Send(result);
        channel.Send(new StatusMessage(CurrentState()));
        RaiseChanged();
    }

    private ConfigResultMessage Accept(byte[] blob)
    {
        byte[] none = new byte[ProtocolCodec.HashLength];
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(blob), _incomingHash))
            return new ConfigResultMessage(false, ConfigRefusal.Incomplete, none);

        try
        {
            ElectionConfig config = ElectionConfig.Parse(blob);
            _config = config;
            return new ConfigResultMessage(true, ConfigRefusal.None, config.Fingerprint);
        }
        catch (InvalidDataException)
        {
            return new ConfigResultMessage(false, ConfigRefusal.Malformed, none);
        }
    }

    private UrnaState CurrentState()
    {
        lock (_lock)
        {
            ExpireIfNeeded();
            if (!IsReady())
                return UrnaState.NotReady;
            return _ticket is null ? UrnaState.Idle : UrnaState.Voting;
        }
    }

    private void ExpireIfNeeded()
    {
        if (_ticket is not null && _clock() >= _expiresAt)
            _ticket = null;
    }

    private void SendStatus()
    {
        SecureChannel? channel;
        lock (_lock)
            channel = _channel;

        try
        {
            channel?.Send(new StatusMessage(CurrentState()));
        }
        catch (TransportClosedException)
        {
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
        }
    }
}
