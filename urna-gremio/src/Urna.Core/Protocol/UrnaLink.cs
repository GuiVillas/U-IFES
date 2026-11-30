using System.Collections.Concurrent;

namespace Urna.Core.Protocol;

public enum LinkState
{
    Disconnected,
    Connecting,

    /// <summary>Conectada, mas a urna não pode receber liberações.</summary>
    NotReady,

    /// <summary>Conectada e pronta: pode liberar um eleitor.</summary>
    Ready,

    /// <summary>Há um eleitor liberado votando.</summary>
    Voting,
}

public sealed record AuthorizeResult(bool Accepted, AuthorizeRefusal Reason)
{
    public string Describe() => Reason switch
    {
        AuthorizeRefusal.None => "",
        AuthorizeRefusal.Busy => "A urna está ocupada com outro eleitor.",
        AuthorizeRefusal.NotReady => "A urna não está pronta para votação.",
        AuthorizeRefusal.InvalidTicket => "A urna recusou o bilhete.",
        _ => "A urna não respondeu.",
    };
}

public sealed record ConfigSendResult(bool Accepted, ConfigRefusal Reason, byte[] Fingerprint)
{
    public string Describe() => Reason switch
    {
        ConfigRefusal.None => "",
        ConfigRefusal.Incomplete => "A urna recebeu a configuração incompleta. Tente de novo.",
        ConfigRefusal.Malformed => "A urna não entendeu a configuração.",
        ConfigRefusal.Busy => "A urna está com um eleitor votando. Envie depois.",
        _ => "A urna não respondeu.",
    };
}

/// <summary>Voto concluído informado pela urna: o bilhete usado e o envelope (opaco nesta fase).</summary>
public sealed record VoteCompletedInfo(byte[] TicketId, byte[] Envelope);

/// <summary>
/// Lado do notebook da conversa com a urna: conecta, acompanha a situação, libera votações e recebe o aviso de voto concluído.
/// Eventos são disparados em thread de segundo plano.
/// </summary>
public sealed class UrnaLink : IDisposable
{
    private static readonly TimeSpan ReceiveSlice = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultReplyTimeout = TimeSpan.FromSeconds(5);

    private const string ConfigKey = "G";
    private const string CollectKey = "L";

    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ProtocolMessage>> _pending = new();
    private readonly object _collectLock = new();
    private List<byte[]>? _collectingVotes;
    private int _collectingExpected = -1;
    private SecureChannel? _channel;
    private Thread? _reader;
    private LinkState _state = LinkState.Disconnected;
    private volatile bool _disposed;

    /// <summary>Situação ou conexão mudou.</summary>
    public event Action? Changed;

    /// <summary>A urna avisou que um voto foi gravado.</summary>
    public event Action<VoteCompletedInfo>? VoteCompleted;

    public LinkState State
    {
        get { lock (_lock) return _state; }
    }

    public bool IsReady => State == LinkState.Ready;

    /// <summary>
    /// Faz o aperto de mão (bloqueia até terminar: chame em segundo plano) e começa a acompanhar a urna.
    /// Lança <see cref="ProtocolException"/> se a chave de pareamento não bater.
    /// </summary>
    public void Connect(IFrameTransport transport, byte[] pairingKey, TimeSpan? handshakeTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_lock)
        {
            if (_channel is not null)
                throw new InvalidOperationException("Já existe uma conexão com a urna.");
        }

        SetState(LinkState.Connecting);
        SecureChannel channel;
        try
        {
            channel = SecureChannel.Establish(transport, pairingKey, ChannelRole.Initiator,
                handshakeTimeout ?? TimeSpan.FromSeconds(10));
        }
        catch
        {
            transport.Dispose();
            SetState(LinkState.Disconnected);
            throw;
        }

        lock (_lock)
        {
            _channel = channel;
            _reader = new Thread(ReadLoop) { IsBackground = true, Name = "UrnaLink" };
        }

        SetState(LinkState.NotReady);
        _reader.Start();
        TrySend(new PingMessage());
    }

    /// <summary>Encerra a conexão (a urna vê a queda e volta ao estado de espera).</summary>
    public void Disconnect()
    {
        SecureChannel? channel;
        lock (_lock)
        {
            channel = _channel;
            _channel = null;
        }

        channel?.Dispose();
        FailPending();
        SetState(LinkState.Disconnected);
    }

    /// <summary>Libera uma votação com o bilhete dado, válido por <paramref name="valid"/>. Só funciona com a urna pronta.</summary>
    public async Task<AuthorizeResult> AuthorizeAsync(byte[] ticketId, TimeSpan valid, TimeSpan? replyTimeout = null)
    {
        if (State != LinkState.Ready)
        {
            return new AuthorizeResult(false,
                State == LinkState.Voting ? AuthorizeRefusal.Busy : AuthorizeRefusal.NotReady);
        }

        ProtocolMessage? reply = await RequestAsync(
            new AuthorizeMessage(ticketId, (int)Math.Ceiling(valid.TotalSeconds)), ticketId, "A", replyTimeout);
        if (reply is AuthorizeAckMessage ack)
        {
            if (ack.Accepted)
                SetState(LinkState.Voting);
            return new AuthorizeResult(ack.Accepted, ack.Reason);
        }

        return new AuthorizeResult(false, AuthorizeRefusal.NoResponse);
    }

    /// <summary>
    /// Envia a configuração da eleição (chapas, fotos e chave pública) em pedaços e espera a urna confirmar.
    /// A urna só fica pronta para votar depois de aceitar. Não use durante uma votação.
    /// </summary>
    public async Task<ConfigSendResult> SendConfigAsync(ElectionConfig config, TimeSpan? replyTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        byte[] blob = config.Serialize();
        if (blob.Length > ElectionConfig.MaxTotalLength)
            throw new ArgumentException("A configuração é grande demais para enviar.");

        byte[] none = new byte[ProtocolCodec.HashLength];
        if (State == LinkState.Disconnected || State == LinkState.Connecting)
            return new ConfigSendResult(false, ConfigRefusal.NoResponse, none);
        if (State == LinkState.Voting)
            return new ConfigSendResult(false, ConfigRefusal.Busy, none);

        var completion = new TaskCompletionSource<ProtocolMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[ConfigKey] = completion;
        try
        {
            bool sent = TrySend(new ConfigStartMessage(blob.Length, System.Security.Cryptography.SHA256.HashData(blob)));
            for (int offset = 0; sent && offset < blob.Length; offset += ProtocolCodec.MaxChunkLength)
            {
                int length = Math.Min(ProtocolCodec.MaxChunkLength, blob.Length - offset);
                sent = TrySend(new ConfigChunkMessage(offset, blob.AsSpan(offset, length).ToArray()));
            }

            if (!sent)
                return new ConfigSendResult(false, ConfigRefusal.NoResponse, none);

            Task finished = await Task.WhenAny(completion.Task, Task.Delay(replyTimeout ?? TimeSpan.FromSeconds(30)));
            if (finished == completion.Task && completion.Task.IsCompletedSuccessfully
                && completion.Task.Result is ConfigResultMessage result)
                return new ConfigSendResult(result.Accepted, result.Reason, result.Fingerprint);

            return new ConfigSendResult(false, ConfigRefusal.NoResponse, none);
        }
        finally
        {
            _pending.TryRemove(ConfigKey, out _);
        }
    }

    /// <summary>Cancela um bilhete na urna. Devolve <c>true</c> se a urna confirmou.</summary>
    public async Task<bool> CancelAsync(byte[] ticketId, TimeSpan? replyTimeout = null)
    {
        ProtocolMessage? reply = await RequestAsync(new CancelMessage(ticketId), ticketId, "C", replyTimeout);
        return reply is CancelAckMessage;
    }

    /// <summary>
    /// Solicita todos os votos selados guardados na urna (apuração). Devolve <c>null</c> se a urna não estiver conectada
    /// ou não responder a tempo.
    /// </summary>
    public async Task<IReadOnlyList<byte[]>?> CollectVotesAsync(TimeSpan? replyTimeout = null)
    {
        if (State == LinkState.Disconnected || State == LinkState.Connecting)
            return null;

        var completion = new TaskCompletionSource<ProtocolMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_collectLock)
        {
            _collectingVotes = new List<byte[]>();
            _collectingExpected = -1;
        }

        _pending[CollectKey] = completion;
        try
        {
            if (!TrySend(new CollectRequestMessage()))
                return null;

            Task finished = await Task.WhenAny(completion.Task, Task.Delay(replyTimeout ?? TimeSpan.FromSeconds(30)));
            if (finished == completion.Task && completion.Task.IsCompletedSuccessfully
                && completion.Task.Result is CollectBatchMessage batch)
            {
                return batch.Envelopes;
            }

            return null;
        }
        finally
        {
            _pending.TryRemove(CollectKey, out _);
            lock (_collectLock)
            {
                _collectingVotes = null;
                _collectingExpected = -1;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Disconnect();
    }

    // ---------------------------------------------------------------------------------------------

    private async Task<ProtocolMessage?> RequestAsync(
        ProtocolMessage request, byte[] ticketId, string kind, TimeSpan? timeout)
    {
        string key = kind + Convert.ToHexString(ticketId);
        var completion = new TaskCompletionSource<ProtocolMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[key] = completion;
        try
        {
            if (!TrySend(request))
                return null;

            Task finished = await Task.WhenAny(completion.Task, Task.Delay(timeout ?? DefaultReplyTimeout));
            return finished == completion.Task && completion.Task.IsCompletedSuccessfully
                ? completion.Task.Result
                : null;
        }
        finally
        {
            _pending.TryRemove(key, out _);
        }
    }

    private bool TrySend(ProtocolMessage message)
    {
        SecureChannel? channel;
        lock (_lock)
            channel = _channel;
        if (channel is null)
            return false;

        try
        {
            channel.Send(message);
            return true;
        }
        catch (TransportClosedException)
        {
            return false;
        }
    }

    private void ReadLoop()
    {
        DateTime lastPing = DateTime.UtcNow;
        while (!_disposed)
        {
            SecureChannel? channel;
            lock (_lock)
                channel = _channel;
            if (channel is null)
                break;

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
            {
                if (DateTime.UtcNow - lastPing >= KeepAlive)
                {
                    lastPing = DateTime.UtcNow;
                    TrySend(new PingMessage());
                }

                continue;
            }

            Handle(message);
        }

        lock (_lock)
        {
            _channel?.Dispose();
            _channel = null;
        }

        FailPending();
        SetState(LinkState.Disconnected);
    }

    private void Handle(ProtocolMessage message)
    {
        switch (message)
        {
            case StatusMessage status:
                SetState(status.State switch
                {
                    UrnaState.Idle => LinkState.Ready,
                    UrnaState.Voting => LinkState.Voting,
                    _ => LinkState.NotReady,
                });
                break;

            case AuthorizeAckMessage ack:
                Complete("A" + Convert.ToHexString(ack.TicketId), ack);
                break;

            case CancelAckMessage ack:
                Complete("C" + Convert.ToHexString(ack.TicketId), ack);
                break;

            case ConfigResultMessage result:
                Complete(ConfigKey, result);
                break;

            case CollectBatchMessage batch:
                HandleCollectBatch(batch);
                break;

            case VoteDoneMessage done:
                try
                {
                    VoteCompleted?.Invoke(new VoteCompletedInfo(done.TicketId, done.Envelope));
                }
                catch (Exception)
                {
                    // Quem trata o voto concluído não pode derrubar a conexão.
                }

                TrySend(new VoteDoneAckMessage(done.TicketId));
                break;
        }
    }

    private void HandleCollectBatch(CollectBatchMessage batch)
    {
        CollectBatchMessage? finalBatch = null;
        lock (_collectLock)
        {
            if (_collectingVotes is null)
                return;

            if (_collectingExpected < 0)
                _collectingExpected = batch.TotalVotes;

            if (batch.TotalVotes != _collectingExpected || batch.StartIndex != _collectingVotes.Count)
                return;

            _collectingVotes.AddRange(batch.Envelopes);
            if (_collectingVotes.Count >= _collectingExpected)
            {
                finalBatch = new CollectBatchMessage(_collectingExpected, 0, _collectingVotes.ToList());
                _collectingVotes = null;
            }
        }

        if (finalBatch is not null)
            Complete(CollectKey, finalBatch);
    }

    private void Complete(string key, ProtocolMessage reply)
    {
        if (_pending.TryGetValue(key, out TaskCompletionSource<ProtocolMessage>? completion))
            completion.TrySetResult(reply);
    }

    private void FailPending()
    {
        foreach (var pair in _pending)
            pair.Value.TrySetCanceled();
    }

    private void SetState(LinkState state)
    {
        bool changed;
        lock (_lock)
        {
            changed = _state != state;
            _state = state;
        }

        if (changed)
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception)
            {
                // Um ouvinte com defeito não pode derrubar a conexão.
            }
        }
    }
}
