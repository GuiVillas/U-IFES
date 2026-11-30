using Urna.Core.Protocol;

namespace Urna.Core.Tests;

/// <summary>Transporte que guarda uma cópia de tudo o que foi enviado (para testar repetição e adulteração).</summary>
internal sealed class RecordingTransport : IFrameTransport
{
    private readonly IFrameTransport _inner;

    public RecordingTransport(IFrameTransport inner) => _inner = inner;

    public List<byte[]> Sent { get; } = new();

    public void Send(byte[] frame)
    {
        Sent.Add((byte[])frame.Clone());
        _inner.Send(frame);
    }

    public byte[]? Receive(TimeSpan timeout) => _inner.Receive(timeout);

    public void Dispose() => _inner.Dispose();
}

/// <summary>Transporte que, quando ligado, adultera o último byte de cada quadro enviado.</summary>
internal sealed class FlippingTransport : IFrameTransport
{
    private readonly IFrameTransport _inner;

    public FlippingTransport(IFrameTransport inner) => _inner = inner;

    public bool Flip { get; set; }

    public void Send(byte[] frame)
    {
        byte[] copy = (byte[])frame.Clone();
        if (Flip)
            copy[^1] ^= 0x01;
        _inner.Send(copy);
    }

    public byte[]? Receive(TimeSpan timeout) => _inner.Receive(timeout);

    public void Dispose() => _inner.Dispose();
}

internal static class Wait
{
    public static bool For(Func<bool> condition, int milliseconds = 4000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(20);
        }

        return condition();
    }
}

public class PairingKeyTests
{
    [Fact]
    public void Code_and_qr_payload_round_trip()
    {
        byte[] key = PairingKey.Generate();

        string code = PairingKey.ToCode(key);
        Assert.Equal(14, code.Split('-').Length);
        Assert.All(code.Split('-'), group => Assert.Equal(4, group.Length));

        Assert.True(PairingKey.TryParse(code, out byte[] fromCode));
        Assert.Equal(key, fromCode);

        string qr = PairingKey.ToQrPayload(key);
        Assert.StartsWith("URNA1:", qr);
        Assert.True(PairingKey.TryParse(qr, out byte[] fromQr));
        Assert.Equal(key, fromQr);
    }

    [Fact]
    public void Known_key_gives_a_known_code()
    {
        // Vetor de teste para o porte em Kotlin (ver PROTOCOL.md): chave 00 01 02 ... 1F.
        byte[] key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

        Assert.Equal("000G-40R4-0M30-E209-185G-R38E-1W81-24GK-2GAH-C5RR-34D1-P70X-3RFP-63ED", PairingKey.ToCode(key));
        Assert.True(PairingKey.TryParse("000G-40R4-0M30-E209-185G-R38E-1W81-24GK-2GAH-C5RR-34D1-P70X-3RFP-63ED", out byte[] parsed));
        Assert.Equal(key, parsed);
    }

    [Fact]
    public void Typing_tolerates_case_spaces_and_lookalike_characters()
    {
        byte[] key = PairingKey.Generate();
        string code = PairingKey.ToCode(key).ToLowerInvariant().Replace("-", "  ");
        Assert.True(PairingKey.TryParse(code, out byte[] parsed));
        Assert.Equal(key, parsed);
    }

    [Fact]
    public void A_typing_mistake_is_detected()
    {
        byte[] key = PairingKey.Generate();
        string code = PairingKey.ToCode(key);

        char first = code[0];
        char other = first == '2' ? '3' : '2';
        string wrong = other + code[1..];

        Assert.False(PairingKey.TryParse(wrong, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCD-EFGH")]
    [InlineData("URNA1:@@@@")]
    public void Garbage_is_rejected(string? text) => Assert.False(PairingKey.TryParse(text, out _));

    [Fact]
    public void Keys_are_random_and_32_bytes()
    {
        byte[] a = PairingKey.Generate();
        byte[] b = PairingKey.Generate();
        Assert.Equal(32, a.Length);
        Assert.NotEqual(a, b);
    }
}

public class ProtocolCodecTests
{
    private static byte[] Ticket(byte seed = 1) => Enumerable.Range(0, 16).Select(i => (byte)(seed + i)).ToArray();

    [Fact]
    public void Every_message_round_trips()
    {
        byte[] t = Ticket();

        Assert.IsType<PingMessage>(ProtocolCodec.Decode(ProtocolCodec.Encode(new PingMessage())));

        var status = (StatusMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new StatusMessage(UrnaState.Voting)));
        Assert.Equal(UrnaState.Voting, status.State);

        var auth = (AuthorizeMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new AuthorizeMessage(t, 600)));
        Assert.Equal(t, auth.TicketId);
        Assert.Equal(600, auth.ValidSeconds);

        var ack = (AuthorizeAckMessage)ProtocolCodec.Decode(
            ProtocolCodec.Encode(new AuthorizeAckMessage(t, false, AuthorizeRefusal.Busy)));
        Assert.Equal(t, ack.TicketId);
        Assert.False(ack.Accepted);
        Assert.Equal(AuthorizeRefusal.Busy, ack.Reason);

        var cancel = (CancelMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new CancelMessage(t)));
        Assert.Equal(t, cancel.TicketId);

        var cancelAck = (CancelAckMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new CancelAckMessage(t, true)));
        Assert.True(cancelAck.WasActive);

        byte[] envelope = { 9, 8, 7 };
        var done = (VoteDoneMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new VoteDoneMessage(t, envelope)));
        Assert.Equal(t, done.TicketId);
        Assert.Equal(envelope, done.Envelope);

        var doneAck = (VoteDoneAckMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new VoteDoneAckMessage(t)));
        Assert.Equal(t, doneAck.TicketId);
    }

    [Fact]
    public void Known_bytes_stay_stable()
    {
        // Vetor de teste para o porte em Kotlin (ver PROTOCOL.md).
        byte[] ticket = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        byte[] encoded = ProtocolCodec.Encode(new AuthorizeMessage(ticket, 600));

        Assert.Equal("10-01-02-03-04-05-06-07-08-09-0A-0B-0C-0D-0E-0F-10-00-00-02-58", BitConverter.ToString(encoded));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x7F })]                 // tipo desconhecido
    [InlineData(new byte[] { 0x01, 0x00 })]           // ping com lixo
    [InlineData(new byte[] { 0x02, 0x09 })]           // situação inexistente
    [InlineData(new byte[] { 0x10, 1, 2, 3 })]        // bilhete curto
    public void Malformed_messages_are_rejected(byte[] data) =>
        Assert.Throws<InvalidDataException>(() => ProtocolCodec.Decode(data));

    [Fact]
    public void Vote_done_with_a_wrong_envelope_length_is_rejected()
    {
        byte[] good = ProtocolCodec.Encode(new VoteDoneMessage(Ticket(), new byte[] { 1, 2, 3 }));
        byte[] truncated = good[..^1];
        Assert.Throws<InvalidDataException>(() => ProtocolCodec.Decode(truncated));
    }

    [Fact]
    public void Tickets_must_have_16_bytes()
    {
        Assert.Throws<ArgumentException>(() => ProtocolCodec.Encode(new CancelMessage(new byte[5])));
    }
}

public class SecureChannelTests
{
    private static (SecureChannel Initiator, SecureChannel Responder, RecordingTransport RecA, InMemoryTransport RawA)
        Connect(byte[]? responderKey = null)
    {
        byte[] key = PairingKey.Generate();
        var (a, b) = InMemoryTransport.CreatePair();
        var rec = new RecordingTransport(a);

        Task<SecureChannel> responder = Task.Run(() =>
            SecureChannel.Establish(b, responderKey ?? key, ChannelRole.Responder, TimeSpan.FromSeconds(5)));
        SecureChannel initiator = SecureChannel.Establish(rec, key, ChannelRole.Initiator, TimeSpan.FromSeconds(5));
        return (initiator, responder.Result, rec, a);
    }

    [Fact]
    public void Messages_flow_in_both_directions()
    {
        var (initiator, responder, _, _) = Connect();
        using (initiator)
        using (responder)
        {
            initiator.Send(new PingMessage());
            Assert.IsType<PingMessage>(responder.Receive(TimeSpan.FromSeconds(2)));

            responder.Send(new StatusMessage(UrnaState.Idle));
            var status = Assert.IsType<StatusMessage>(initiator.Receive(TimeSpan.FromSeconds(2)));
            Assert.Equal(UrnaState.Idle, status.State);

            for (int i = 0; i < 50; i++)
                initiator.Send(new PingMessage());
            for (int i = 0; i < 50; i++)
                Assert.IsType<PingMessage>(responder.Receive(TimeSpan.FromSeconds(2)));
        }
    }

    [Fact]
    public void Receive_times_out_with_null()
    {
        var (initiator, responder, _, _) = Connect();
        using (initiator)
        using (responder)
        {
            Assert.Null(responder.Receive(TimeSpan.FromMilliseconds(100)));
        }
    }

    [Fact]
    public void A_different_pairing_key_cannot_connect()
    {
        byte[] key = PairingKey.Generate();
        byte[] other = PairingKey.Generate();
        var (a, b) = InMemoryTransport.CreatePair();

        Task<SecureChannel> responder = Task.Run(() =>
            SecureChannel.Establish(b, other, ChannelRole.Responder, TimeSpan.FromSeconds(1)));

        Assert.Throws<ProtocolException>(() =>
            SecureChannel.Establish(a, key, ChannelRole.Initiator, TimeSpan.FromSeconds(1)));
        Assert.Throws<AggregateException>(() => responder.Result);
        a.Dispose();
        b.Dispose();
    }

    [Fact]
    public void A_repeated_frame_is_rejected()
    {
        var (initiator, responder, rec, raw) = Connect();
        using (initiator)
        using (responder)
        {
            initiator.Send(new PingMessage());
            Assert.IsType<PingMessage>(responder.Receive(TimeSpan.FromSeconds(2)));

            raw.Send(rec.Sent[^1]); // o mesmo quadro de novo
            Assert.Throws<ProtocolException>(() => responder.Receive(TimeSpan.FromSeconds(2)));
        }
    }

    [Fact]
    public void A_tampered_frame_is_rejected()
    {
        byte[] key = PairingKey.Generate();
        var (a, b) = InMemoryTransport.CreatePair();
        var flipping = new FlippingTransport(a);

        Task<SecureChannel> responderTask = Task.Run(() =>
            SecureChannel.Establish(b, key, ChannelRole.Responder, TimeSpan.FromSeconds(5)));
        using SecureChannel initiator = SecureChannel.Establish(flipping, key, ChannelRole.Initiator, TimeSpan.FromSeconds(5));
        using SecureChannel responder = responderTask.Result;

        initiator.Send(new PingMessage());
        Assert.IsType<PingMessage>(responder.Receive(TimeSpan.FromSeconds(2)));

        flipping.Flip = true;
        initiator.Send(new PingMessage());
        Assert.Throws<ProtocolException>(() => responder.Receive(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void Ciphertext_does_not_contain_the_plain_message()
    {
        var (initiator, responder, rec, _) = Connect();
        using (initiator)
        using (responder)
        {
            byte[] ticket = Enumerable.Range(1, 16).Select(i => (byte)(i * 7)).ToArray();
            initiator.Send(new CancelMessage(ticket));

            Assert.True(rec.Sent[^1].AsSpan().IndexOf(ticket) < 0);
        }
    }
}

public class UrnaLinkTests
{
    private sealed class Rig : IDisposable
    {
        public Rig(Func<DateTimeOffset>? clock = null, bool requireConfig = false)
        {
            Key = PairingKey.Generate();
            var (a, b) = InMemoryTransport.CreatePair();
            Urna = new SimulatedUrna(b, Key, clock, requireConfig);
            Urna.Start();
            Link = new UrnaLink();
            Link.Connect(a, Key);
            LinkState expected = requireConfig ? LinkState.NotReady : LinkState.Ready;
            Assert.True(Wait.For(() => Urna.IsConnected && Link.State == expected), "A urna deveria conectar.");
        }

        public byte[] Key { get; }
        public SimulatedUrna Urna { get; }
        public UrnaLink Link { get; }

        public static byte[] Ticket() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);

        public void Dispose()
        {
            Link.Dispose();
            Urna.Dispose();
        }
    }

    [Fact]
    public async Task Authorize_then_vote_completes_the_cycle()
    {
        using var rig = new Rig();
        VoteCompletedInfo? completed = null;
        rig.Link.VoteCompleted += info => completed = info;
        byte[] ticket = Rig.Ticket();

        AuthorizeResult result = await rig.Link.AuthorizeAsync(ticket, TimeSpan.FromMinutes(10));

        Assert.True(result.Accepted);
        Assert.Equal(ticket, rig.Urna.ActiveTicket);
        Assert.Equal(LinkState.Voting, rig.Link.State);

        Assert.True(rig.Urna.CastVote());
        Assert.True(Wait.For(() => completed is not null));
        Assert.Equal(ticket, completed!.TicketId);
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));
        Assert.Null(rig.Urna.ActiveTicket);
        Assert.Equal(1, rig.Urna.VotesCast);
    }

    [Fact]
    public async Task A_second_authorization_is_refused_while_busy()
    {
        using var rig = new Rig();
        Assert.True((await rig.Link.AuthorizeAsync(Rig.Ticket(), TimeSpan.FromMinutes(10))).Accepted);

        AuthorizeResult second = await rig.Link.AuthorizeAsync(Rig.Ticket(), TimeSpan.FromMinutes(10));

        Assert.False(second.Accepted);
        Assert.Equal(AuthorizeRefusal.Busy, second.Reason);
    }

    [Fact]
    public async Task A_not_ready_urna_refuses()
    {
        using var rig = new Rig();
        rig.Urna.Ready = false;
        Assert.True(Wait.For(() => rig.Link.State == LinkState.NotReady));

        AuthorizeResult result = await rig.Link.AuthorizeAsync(Rig.Ticket(), TimeSpan.FromMinutes(10));

        Assert.False(result.Accepted);
        Assert.Equal(AuthorizeRefusal.NotReady, result.Reason);
    }

    [Fact]
    public async Task Cancel_frees_the_urna()
    {
        using var rig = new Rig();
        byte[] ticket = Rig.Ticket();
        Assert.True((await rig.Link.AuthorizeAsync(ticket, TimeSpan.FromMinutes(10))).Accepted);

        Assert.True(await rig.Link.CancelAsync(ticket));

        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));
        Assert.Null(rig.Urna.ActiveTicket);
        Assert.False(rig.Urna.CastVote());
    }

    [Fact]
    public async Task An_expired_ticket_cannot_be_used_to_vote()
    {
        var clock = new FakeClock();
        using var rig = new Rig(clock.Get);
        Assert.True((await rig.Link.AuthorizeAsync(Rig.Ticket(), TimeSpan.FromMinutes(10))).Accepted);

        clock.Advance(TimeSpan.FromMinutes(11));

        Assert.False(rig.Urna.CastVote());
        Assert.Null(rig.Urna.ActiveTicket);
    }

    [Fact]
    public void Wrong_pairing_key_fails_to_connect()
    {
        var (a, b) = InMemoryTransport.CreatePair();
        using var urna = new SimulatedUrna(b, PairingKey.Generate());
        urna.Start();
        using var link = new UrnaLink();

        Assert.Throws<ProtocolException>(() => link.Connect(a, PairingKey.Generate(), TimeSpan.FromSeconds(1)));
        Assert.Equal(LinkState.Disconnected, link.State);
    }

    [Fact]
    public async Task Authorize_without_connection_is_refused()
    {
        using var link = new UrnaLink();
        AuthorizeResult result = await link.AuthorizeAsync(Rig.Ticket(), TimeSpan.FromMinutes(10));
        Assert.False(result.Accepted);
    }

    [Fact]
    public void Link_notices_when_the_urna_goes_away()
    {
        using var rig = new Rig();
        rig.Urna.Dispose();
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Disconnected));
    }
}
