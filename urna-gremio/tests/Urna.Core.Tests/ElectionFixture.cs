using Urna.Core.Elections;
using Urna.Core.Security;
using Urna.Core.Slates;
using Urna.Core.Storage;
using Urna.Core.Users;
using Urna.Core.Voters;

namespace Urna.Core.Tests;

/// <summary>Eleição pronta para teste: relógio falso, serviços e o master "ana" já logado.</summary>
internal sealed class ElectionFixture : IDisposable
{
    public const string OperatorPassword = "mesa-senha-1";

    private readonly TempDir _dir = new();

    public ElectionFixture()
    {
        Vault = TestVault.Create(_dir.Dir, Clock.Get);
        Users = new UserService(Vault, KdfParams.ForTests, Clock.Get);
        Slates = new SlateService(Vault, Users);
        Settings = new ElectionSettingsService(Vault, Users);
        Voters = new VoterService(Vault, Users);
        Keys = new ElectionKeyService(Vault, Users, KdfParams.ForTests);
        ConfigBuilder = new ElectionConfigService(Vault, Users, Settings, Slates, Keys);
        Counter = new ElectionCountService(Vault, Users, Keys, Slates);
        Ana = Users.Login("ana", TestVault.Pw1);
    }

    public FakeClock Clock { get; } = new();
    public ElectionVault Vault { get; }
    public UserService Users { get; }
    public SlateService Slates { get; }
    public ElectionSettingsService Settings { get; }
    public VoterService Voters { get; }
    public ElectionKeyService Keys { get; }
    public ElectionConfigService ConfigBuilder { get; }
    public ElectionCountService Counter { get; }
    public Session Ana { get; }

    public Session LoginMesario()
    {
        Users.CreateUser(Ana, "Mesário Um", "mesa1", OperatorPassword, Role.Mesario);
        return Users.Login("mesa1", OperatorPassword);
    }

    public Session LoginAuditor()
    {
        Users.CreateUser(Ana, "Auditor Um", "audit1", OperatorPassword, Role.Auditor);
        return Users.Login("audit1", OperatorPassword);
    }

    /// <summary>Muda o estado direto no banco (a abertura de verdade só existe na Fase 6).</summary>
    public void SetState(string state) =>
        TestVault.Exec(Vault, $"UPDATE eleicao SET estado = '{state}' WHERE id = 1;");

    public long LogCount(string action) => Vault.Log.Read().LongCount(e => e.Acao == action);

    public long SlateCount() => TestVault.Scalar<long>(Vault, "SELECT count(*) FROM chapa;");

    public long VoterCount() => TestVault.Scalar<long>(Vault, "SELECT count(*) FROM eleitor;");

    public void Dispose()
    {
        Vault.Dispose();
        _dir.Dispose();
    }
}

internal static class TestImages
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegHeader = [0xFF, 0xD8, 0xFF, 0xE0];

    public static byte[] Png(int size = 1000) => WithHeader(PngHeader, size);

    public static byte[] Jpeg(int size = 1000) => WithHeader(JpegHeader, size);

    private static byte[] WithHeader(byte[] header, int size)
    {
        byte[] data = new byte[size];
        header.CopyTo(data, 0);
        for (int i = header.Length; i < size; i++)
            data[i] = (byte)(i % 251);
        return data;
    }
}
