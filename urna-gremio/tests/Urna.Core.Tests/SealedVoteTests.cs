using Urna.Core.Elections;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Users;
using Urna.Core.Voting;

namespace Urna.Core.Tests;

/// <summary>Vetores gerados fora do .NET (Python/cryptography): o port em Kotlin precisa reproduzir os mesmos bytes.</summary>
internal static class Vectors
{
    public static readonly byte[] ElectionPrivate = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    public static readonly byte[] ElectionPublic = Convert.FromHexString(
        "515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354");

    public static readonly byte[] EphemeralPrivate = Enumerable.Range(0x21, 32).Select(i => (byte)i).ToArray();

    public static readonly byte[] EphemeralPublic = Convert.FromHexString(
        "1f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b");

    public static readonly byte[] Nonce = Enumerable.Range(0, 12).Select(i => (byte)i).ToArray();

    public static readonly byte[] Padding = Enumerable.Range(0x50, 23).Select(i => (byte)i).ToArray();

    public const string Fingerprint = "ca5f30154a8f7c61be95000c3842be20363b9ac6a7708c3a1e8239b42ba64335";

    /// <summary>Voto na chapa "07" selado com as chaves e o nonce acima.</summary>
    public static readonly byte[] Envelope = Convert.FromHexString(
        "011f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b" +
        "000102030405060708090a0b" +
        "35399604598de14e52062bdfd8880da5200d12e2a8073317c7c73e0c13fae5604624b9abbcf90daeaeb64a991c1c84a4");

    /// <summary>Configuração com 2 chapas (a 1ª com foto de 3 bytes e dois integrantes), 2 dígitos.</summary>
    public static readonly byte[] Config = Convert.FromHexString(
        "0102515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354" +
        "000d4772c3aa6d696f20546573746500020002303100084368617061205" + "56d00064a756e746f730000000301020302" +
        "0003416e61000a507265736964656e746500054272756e6f0000" +
        "00023032000a436861706120446f697300000000000000");

    public const string ConfigSha256 = "09be7e694872119933c0c7457037ce9297fdf8f8db21e9983ecb062d81b1e41d";
}

public class SealedVoteTests
{
    [Fact]
    public void Known_vector_opens_and_is_reproduced_byte_for_byte()
    {
        VoteChoice opened = SealedVote.Open(Vectors.Envelope, Vectors.ElectionPrivate, Vectors.ElectionPublic);
        Assert.Equal(VoteChoice.ForSlate("07"), opened);

        byte[] sealedAgain = SealedVote.SealDeterministic(VoteChoice.ForSlate("07"), Vectors.ElectionPublic,
            Vectors.EphemeralPrivate, Vectors.EphemeralPublic, Vectors.Nonce, Vectors.Padding);
        Assert.Equal(Vectors.Envelope, sealedAgain);
        Assert.Equal(Vectors.Fingerprint, Convert.ToHexString(SealedVote.Fingerprint(Vectors.ElectionPublic)).ToLowerInvariant());
        Assert.Equal("CA5F-3015-4A8F-7C61", SealedVote.ShortFingerprint(Vectors.ElectionPublic));
    }

    [Fact]
    public void Every_kind_of_vote_round_trips_with_a_fixed_envelope_size()
    {
        (byte[] priv, byte[] pub) = SealedVote.GenerateKeyPair();
        foreach (VoteChoice choice in new[]
                 {
                     VoteChoice.ForSlate("1"), VoteChoice.ForSlate("42"), VoteChoice.ForSlate("123456"),
                     VoteChoice.BlankVote, VoteChoice.NullVote,
                 })
        {
            byte[] envelope = SealedVote.Seal(choice, pub);
            Assert.Equal(SealedVote.EnvelopeLength, envelope.Length);
            Assert.Equal(choice, SealedVote.Open(envelope, priv, pub));
        }
    }

    [Fact]
    public void Sealing_the_same_vote_twice_gives_different_bytes()
    {
        (_, byte[] pub) = SealedVote.GenerateKeyPair();
        Assert.NotEqual(SealedVote.Seal(VoteChoice.BlankVote, pub), SealedVote.Seal(VoteChoice.BlankVote, pub));
    }

    [Fact]
    public void Another_election_key_cannot_open_the_vote()
    {
        (byte[] priv2, byte[] pub2) = SealedVote.GenerateKeyPair();
        Assert.Throws<InvalidDataException>(() => SealedVote.Open(Vectors.Envelope, priv2, pub2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(65)]
    [InlineData(70)]
    [InlineData(80)]
    [InlineData(100)]
    [InlineData(124)]
    public void Any_changed_byte_is_detected(int index)
    {
        byte[] tampered = (byte[])Vectors.Envelope.Clone();
        tampered[index] ^= 0x01;
        Assert.ThrowsAny<Exception>(() => SealedVote.Open(tampered, Vectors.ElectionPrivate, Vectors.ElectionPublic));
    }

    [Fact]
    public void Wrong_length_is_refused()
    {
        Assert.Throws<InvalidDataException>(() =>
            SealedVote.Open(Vectors.Envelope[..^1], Vectors.ElectionPrivate, Vectors.ElectionPublic));
    }

    [Theory]
    [InlineData(VoteKind.Slate, "")]
    [InlineData(VoteKind.Slate, "1234567")]
    [InlineData(VoteKind.Slate, "1a")]
    [InlineData(VoteKind.Blank, "01")]
    [InlineData(VoteKind.Null, "01")]
    public void Invalid_choices_are_not_sealed(VoteKind kind, string number)
    {
        Assert.Throws<ArgumentException>(() => SealedVote.Seal(new VoteChoice(kind, number), Vectors.ElectionPublic));
    }
}

public class ElectionKeyServiceTests
{
    [Fact]
    public void Generate_needs_both_masters_in_any_order_and_logs_without_secrets()
    {
        using var f = new ElectionFixture();
        Assert.Null(f.Keys.Get(f.Ana));

        CeremonyResult result = f.Keys.Generate(f.Ana, TestVault.Pw2, TestVault.Pw1);

        ElectionKeyInfo info = f.Keys.Get(f.Ana)!;
        Assert.Equal(64, info.PublicKey.Length);
        Assert.Equal(f.Vault.Log.HeadHash(), result.HeadHash);
        string details = f.Vault.Log.Read().Single(e => e.Acao == "CHAVE_ELEICAO_GERADA").Detalhes;
        Assert.Contains(info.Fingerprint, details);
        Assert.Contains("ana", details);
        Assert.Contains("bruno", details);
        Assert.DoesNotContain(TestVault.Pw1, details);
    }

    [Theory]
    [InlineData(TestVault.Pw1, TestVault.Pw1)]
    [InlineData(TestVault.Pw1, "errada-dois-5678")]
    public void One_master_alone_cannot_generate(string a, string b)
    {
        using var f = new ElectionFixture();
        Assert.ThrowsAny<AuthenticationFailedException>(() => f.Keys.Generate(f.Ana, a, b));
        Assert.Null(f.Keys.Get(f.Ana));
    }

    [Fact]
    public void Regenerating_replaces_the_key_and_is_logged_differently()
    {
        using var f = new ElectionFixture();
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);
        byte[] first = f.Keys.Get(f.Ana)!.PublicKey;

        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);

        Assert.NotEqual(first, f.Keys.Get(f.Ana)!.PublicKey);
        Assert.Equal(1, f.LogCount("CHAVE_ELEICAO_GERADA"));
        Assert.Equal(1, f.LogCount("CHAVE_ELEICAO_REFEITA"));
    }

    [Fact]
    public void The_private_key_opens_only_with_both_passwords_and_decrypts_votes()
    {
        using var f = new ElectionFixture();
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);
        byte[] pub = f.Keys.Get(f.Ana)!.PublicKey;
        byte[] envelope = SealedVote.Seal(VoteChoice.ForSlate("03"), pub);

        foreach ((string a, string b) in new[] { (TestVault.Pw1, TestVault.Pw2), (TestVault.Pw2, TestVault.Pw1) })
        {
            byte[] priv = f.Keys.UnlockPrivateKey(f.Ana, a, b);
            Assert.Equal(VoteChoice.ForSlate("03"), SealedVote.Open(envelope, priv, pub));
        }

        Assert.Equal(2, f.LogCount("CHAVE_ELEICAO_ABERTA"));
        Assert.ThrowsAny<AuthenticationFailedException>(() =>
            f.Keys.UnlockPrivateKey(f.Ana, TestVault.Pw1, TestVault.Pw1));
    }

    [Fact]
    public void Unlock_without_a_key_says_so()
    {
        using var f = new ElectionFixture();
        Assert.Throws<InvalidOperationException>(() =>
            f.Keys.UnlockPrivateKey(f.Ana, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void The_key_cannot_be_generated_after_the_election_opens()
    {
        using var f = new ElectionFixture();
        f.SetState("ABERTA");
        Assert.Throws<ElectionLockedException>(() => f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void Only_masters_manage_the_key()
    {
        using var f = new ElectionFixture();
        Session mesario = f.LoginMesario();
        Assert.Throws<AccessDeniedException>(() => f.Keys.Generate(mesario, TestVault.Pw1, TestVault.Pw2));
        Assert.Throws<AccessDeniedException>(() => f.Keys.Get(mesario));
    }

    [Fact]
    public void Open_election_needs_the_key()
    {
        using var f = new ElectionFixture();
        f.Slates.Create(f.Ana, "01", "Chapa Um");
        f.Voters.Create(f.Ana, "A001");
        var lifecycle = new ElectionLifecycleService(f.Vault, f.Users);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2));
        Assert.Contains("chave", ex.Message);
    }
}

public class ElectionConfigTests
{
    [Fact]
    public void Known_vector_parses_and_serializes_back_to_the_same_bytes()
    {
        Assert.Equal(Vectors.ConfigSha256,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Vectors.Config)).ToLowerInvariant());

        ElectionConfig config = ElectionConfig.Parse(Vectors.Config);

        Assert.Equal("Grêmio Teste", config.ElectionName);
        Assert.Equal(2, config.BallotDigits);
        Assert.Equal(Vectors.ElectionPublic, config.PublicKey);
        Assert.Equal(2, config.Slates.Count);
        ConfigSlate first = config.Slates[0];
        Assert.Equal(("01", "Chapa Um", "Juntos"), (first.Number, first.Name, first.Slogan));
        Assert.Equal(new byte[] { 1, 2, 3 }, first.Photo);
        Assert.Equal(new[] { new ConfigMember("Ana", "Presidente"), new ConfigMember("Bruno", "") }, first.Members);
        Assert.Empty(config.Slates[1].Photo);
        Assert.Equal("Chapa Dois", config.FindSlate("02")!.Name);
        Assert.Null(config.FindSlate("99"));

        Assert.Equal(Vectors.Config, config.Serialize());
    }

    [Fact]
    public void Damaged_configurations_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => ElectionConfig.Parse(Vectors.Config[..^1]));
        Assert.Throws<InvalidDataException>(() => ElectionConfig.Parse(Vectors.Config.Append((byte)0).ToArray()));

        byte[] wrongVersion = (byte[])Vectors.Config.Clone();
        wrongVersion[0] = 9;
        Assert.Throws<InvalidDataException>(() => ElectionConfig.Parse(wrongVersion));

        byte[] wrongDigits = (byte[])Vectors.Config.Clone();
        wrongDigits[1] = 3;
        Assert.Throws<InvalidDataException>(() => ElectionConfig.Parse(wrongDigits));

        var duplicate = new ElectionConfig("X", 2, Vectors.ElectionPublic, new[]
        {
            new ConfigSlate("01", "A", "", Array.Empty<byte>(), Array.Empty<ConfigMember>()),
            new ConfigSlate("01", "B", "", Array.Empty<byte>(), Array.Empty<ConfigMember>()),
        });
        Assert.Throws<InvalidDataException>(() => ElectionConfig.Parse(duplicate.Serialize()));
    }

    [Fact]
    public void Config_messages_round_trip_and_reject_malformed_input()
    {
        byte[] hash = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var start = (ConfigStartMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new ConfigStartMessage(1234, hash)));
        Assert.Equal(1234, start.TotalLength);
        Assert.Equal(hash, start.Sha256);

        var chunk = (ConfigChunkMessage)ProtocolCodec.Decode(ProtocolCodec.Encode(new ConfigChunkMessage(32768, new byte[] { 9, 8, 7 })));
        Assert.Equal(32768, chunk.Offset);
        Assert.Equal(new byte[] { 9, 8, 7 }, chunk.Data);

        var result = (ConfigResultMessage)ProtocolCodec.Decode(
            ProtocolCodec.Encode(new ConfigResultMessage(true, ConfigRefusal.None, hash)));
        Assert.True(result.Accepted);
        Assert.Equal(hash, result.Fingerprint);

        byte[] badChunk = ProtocolCodec.Encode(new ConfigChunkMessage(0, new byte[] { 1, 2, 3 }));
        Assert.Throws<InvalidDataException>(() => ProtocolCodec.Decode(badChunk[..^1]));
        Assert.Throws<InvalidDataException>(() => ProtocolCodec.Decode(ProtocolCodec.Encode(new ConfigStartMessage(1, hash))[..10]));
        Assert.Throws<ArgumentException>(() => ProtocolCodec.Encode(new ConfigChunkMessage(0, new byte[ProtocolCodec.MaxChunkLength + 1])));
    }

    [Fact]
    public void Builder_collects_slates_photo_digits_and_key()
    {
        using var f = new ElectionFixture();
        Assert.Throws<InvalidOperationException>(() => f.ConfigBuilder.Build(f.Ana));

        f.Slates.Create(f.Ana, "01", "Chapa Um", "Juntos",
            members: new[] { new Urna.Core.Slates.SlateMember("Ana", "Presidente") });
        Assert.Throws<InvalidOperationException>(() => f.ConfigBuilder.Build(f.Ana));

        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);
        ElectionConfig config = f.ConfigBuilder.Build(f.Ana);

        Assert.Equal("Grêmio Teste", config.ElectionName);
        Assert.Equal(2, config.BallotDigits);
        Assert.Equal(f.Keys.Get(f.Ana)!.PublicKey, config.PublicKey);
        ConfigSlate slate = Assert.Single(config.Slates);
        Assert.Equal(("01", "Chapa Um", "Juntos"), (slate.Number, slate.Name, slate.Slogan));
        Assert.Equal(new ConfigMember("Ana", "Presidente"), Assert.Single(slate.Members));
        Assert.Equal(config.Serialize(), ElectionConfig.Parse(config.Serialize()).Serialize());

        Assert.Throws<AccessDeniedException>(() => f.ConfigBuilder.Build(f.LoginMesario()));
    }
}

public class UrnaConfigLinkTests
{
    private static ElectionConfig SampleConfig(byte[] publicKey, int photoBytes = 0) =>
        new("Grêmio Teste", 2, publicKey, new[]
        {
            new ConfigSlate("01", "Chapa Um", "Juntos", new byte[photoBytes], Array.Empty<ConfigMember>()),
            new ConfigSlate("02", "Chapa Dois", "", Array.Empty<byte>(), Array.Empty<ConfigMember>()),
        });

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Key = PairingKey.Generate();
            var (a, b) = InMemoryTransport.CreatePair();
            Urna = new SimulatedUrna(b, Key, requireConfig: true);
            Urna.Start();
            Link = new UrnaLink();
            Link.Connect(a, Key);
            Assert.True(Wait.For(() => Urna.IsConnected && Link.State == LinkState.NotReady));
        }

        public byte[] Key { get; }
        public SimulatedUrna Urna { get; }
        public UrnaLink Link { get; }

        public void Dispose()
        {
            Link.Dispose();
            Urna.Dispose();
        }
    }

    [Fact]
    public async Task The_urna_only_becomes_ready_after_accepting_the_configuration()
    {
        using var rig = new Rig();
        byte[] ticket = new byte[16];

        AuthorizeResult early = await rig.Link.AuthorizeAsync(ticket, TimeSpan.FromMinutes(10));
        Assert.False(early.Accepted);

        (_, byte[] pub) = SealedVote.GenerateKeyPair();
        ElectionConfig config = SampleConfig(pub, photoBytes: 100_000);
        ConfigSendResult sent = await rig.Link.SendConfigAsync(config);

        Assert.True(sent.Accepted);
        Assert.Equal(config.Fingerprint, sent.Fingerprint);
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));
        Assert.Equal(config.Serialize(), rig.Urna.Config!.Serialize());
    }

    [Fact]
    public async Task A_sealed_vote_stays_in_the_urna_and_the_notebook_only_gets_the_ticket()
    {
        using var rig = new Rig();
        (byte[] priv, byte[] pub) = SealedVote.GenerateKeyPair();
        Assert.True((await rig.Link.SendConfigAsync(SampleConfig(pub))).Accepted);
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));

        VoteCompletedInfo? completed = null;
        rig.Link.VoteCompleted += info => completed = info;
        byte[] ticket = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        Assert.True((await rig.Link.AuthorizeAsync(ticket, TimeSpan.FromMinutes(10))).Accepted);

        Assert.True(rig.Urna.CastVote(VoteChoice.ForSlate("02")));

        Assert.True(Wait.For(() => completed is not null));
        Assert.Equal(ticket, completed!.TicketId);
        Assert.Empty(completed.Envelope);
        byte[] stored = Assert.Single(rig.Urna.SealedVotes);
        Assert.Equal(VoteChoice.ForSlate("02"), SealedVote.Open(stored, priv, pub));
        Assert.True(stored.AsSpan().IndexOf(ticket) < 0);
    }

    [Fact]
    public async Task Configuration_is_refused_while_someone_is_voting()
    {
        using var rig = new Rig();
        (_, byte[] pub) = SealedVote.GenerateKeyPair();
        Assert.True((await rig.Link.SendConfigAsync(SampleConfig(pub))).Accepted);
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));
        Assert.True((await rig.Link.AuthorizeAsync(new byte[16].Select((_, i) => (byte)(i + 1)).ToArray(), TimeSpan.FromMinutes(10))).Accepted);

        ConfigSendResult sent = await rig.Link.SendConfigAsync(SampleConfig(pub));

        Assert.False(sent.Accepted);
        Assert.Equal(ConfigRefusal.Busy, sent.Reason);
    }

    [Fact]
    public async Task Sending_without_a_connection_reports_no_response()
    {
        using var link = new UrnaLink();
        (_, byte[] pub) = SealedVote.GenerateKeyPair();
        ConfigSendResult sent = await link.SendConfigAsync(SampleConfig(pub));
        Assert.False(sent.Accepted);
        Assert.Equal(ConfigRefusal.NoResponse, sent.Reason);
    }

    [Fact]
    public async Task Collect_votes_retrieves_all_sealed_votes_from_urna_and_counts_with_commission_rules()
    {
        using var f = new ElectionFixture();
        f.Slates.Create(f.Ana, "01", "Chapa Um", fiscal: "Maria Fiscal");
        f.Slates.Create(f.Ana, "02", "Chapa Dois");
        var v1 = f.Voters.Create(f.Ana, "2024A01", "Aluno 1", "1A");
        var v2 = f.Voters.Create(f.Ana, "2024A02", "Aluno 2", "1A");
        var v3 = f.Voters.Create(f.Ana, "2024A03", "Aluno 3", "1A");
        var v4 = f.Voters.Create(f.Ana, "2024A04", "Aluno 4", "1A");
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);

        using var rig = new Rig();
        ElectionConfig config = f.ConfigBuilder.Build(f.Ana);
        Assert.True((await rig.Link.SendConfigAsync(config)).Accepted);
        Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));

        var lifecycle = new ElectionLifecycleService(f.Vault, f.Users);
        var desk = new Urna.Core.Voters.VotingDeskService(f.Vault, f.Users);
        lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2);

        rig.Link.VoteCompleted += info => desk.CompleteVote(info.TicketId);

        foreach ((long voterId, VoteChoice choice) in new[]
                 {
                     (v1.Id, VoteChoice.ForSlate("01")),
                     (v2.Id, VoteChoice.ForSlate("01")),
                     (v3.Id, VoteChoice.BlankVote),
                     (v4.Id, VoteChoice.NullVote),
                 })
        {
            var rel = desk.Approve(f.Ana, voterId);
            Assert.True((await rig.Link.AuthorizeAsync(rel.TicketId, TimeSpan.FromMinutes(10))).Accepted);
            Assert.True(rig.Urna.CastVote(choice));
            Assert.True(Wait.For(() => rig.Link.State == LinkState.Ready));
        }

        lifecycle.Close(f.Ana, TestVault.Pw1, TestVault.Pw2);

        IReadOnlyList<byte[]>? collected = await rig.Link.CollectVotesAsync();
        Assert.NotNull(collected);
        Assert.Equal(4, collected!.Count);

        var (_, countResult) = f.Counter.Count(f.Ana, TestVault.Pw1, TestVault.Pw2, collected);
        Assert.Equal(4, countResult.TotalSealedVotes);
        Assert.Equal(4, countResult.TotalVotersMarkedVoted);
        Assert.Equal(3, countResult.ValidVotes); // 2 em chapas + 1 branco (nulo fica de fora)
        Assert.Equal(1, countResult.BlankVotes);
        Assert.Equal(1, countResult.NullVotes);
        Assert.False(countResult.IsAnnulledByBlankMajority);
        Assert.Equal("01", countResult.WinnerNumber);

        string html = f.Counter.BuildFinalReportHtml(countResult);
        Assert.Contains("Chapa Um", html);
        Assert.Contains("Maria Fiscal", html);
    }

    [Fact]
    public void Blank_majority_strictly_over_50_percent_annuls_the_election()
    {
        using var f = new ElectionFixture();
        f.Slates.Create(f.Ana, "01", "Chapa Única");
        f.Voters.Create(f.Ana, "2024A01");
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);
        byte[] pub = f.Keys.Get(f.Ana)!.PublicKey;

        var lifecycle = new ElectionLifecycleService(f.Vault, f.Users);
        lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2);
        lifecycle.Close(f.Ana, TestVault.Pw1, TestVault.Pw2);

        // 50% exato (1 chapa, 1 branco) NÃO anula
        byte[][] exact50 =
        {
            SealedVote.Seal(VoteChoice.ForSlate("01"), pub),
            SealedVote.Seal(VoteChoice.BlankVote, pub),
        };
        var (_, res50) = f.Counter.Count(f.Ana, TestVault.Pw1, TestVault.Pw2, exact50);
        Assert.False(res50.IsAnnulledByBlankMajority);
        Assert.Equal("01", res50.WinnerNumber);

        // > 50% dos válidos (1 chapa, 2 brancos, 5 nulos) ANULA
        byte[][] over50 =
        {
            SealedVote.Seal(VoteChoice.ForSlate("01"), pub),
            SealedVote.Seal(VoteChoice.BlankVote, pub),
            SealedVote.Seal(VoteChoice.BlankVote, pub),
            SealedVote.Seal(VoteChoice.NullVote, pub),
        };
        var (_, resOver) = f.Counter.Count(f.Ana, TestVault.Pw1, TestVault.Pw2, over50);
        Assert.True(resOver.IsAnnulledByBlankMajority);
        Assert.Null(resOver.WinnerNumber);
        Assert.Contains("ANULADA", resOver.OutcomeTitle);
    }
}
