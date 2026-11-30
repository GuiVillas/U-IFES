using Urna.Core.Elections;
using Urna.Core.Pairing;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Users;

namespace Urna.Core.Tests;

public class PairingServiceTests
{
    private static PairingService Service(ElectionFixture f) => new(f.Vault, f.Users);

    [Fact]
    public void The_key_is_created_once_and_stays_the_same()
    {
        using var f = new ElectionFixture();
        PairingService service = Service(f);

        byte[] first = service.GetOrCreateKey(f.Ana);
        byte[] second = service.GetOrCreateKey(f.Ana);

        Assert.Equal(PairingKey.Length, first.Length);
        Assert.Equal(first, second);
        Assert.Equal(1, f.LogCount("PAREAMENTO_CRIADO"));
    }

    [Fact]
    public void Only_masters_can_read_the_key()
    {
        using var f = new ElectionFixture();
        Session mesario = f.LoginMesario();
        Session auditor = f.LoginAuditor();

        Assert.Throws<AccessDeniedException>(() => Service(f).GetOrCreateKey(mesario));
        Assert.Throws<AccessDeniedException>(() => Service(f).GetOrCreateKey(auditor));
        Assert.Throws<AccessDeniedException>(() => Service(f).Regenerate(mesario));
    }

    [Fact]
    public void Regenerating_changes_the_key_and_is_logged_without_the_key()
    {
        using var f = new ElectionFixture();
        PairingService service = Service(f);
        byte[] before = service.GetOrCreateKey(f.Ana);

        byte[] after = service.Regenerate(f.Ana);

        Assert.NotEqual(before, after);
        Assert.Equal(after, service.GetOrCreateKey(f.Ana));
        Assert.Equal(1, f.LogCount("PAREAMENTO_REGERADO"));

        string everything = string.Join("|", f.Vault.Log.Read().Select(e => e.Detalhes));
        Assert.DoesNotContain(Convert.ToHexString(before), everything);
        Assert.DoesNotContain(Convert.ToHexString(after), everything);
        Assert.DoesNotContain(PairingKey.ToCode(after), everything);
    }

    [Fact]
    public void The_key_cannot_be_regenerated_after_the_election_leaves_preparation()
    {
        using var f = new ElectionFixture();
        Service(f).GetOrCreateKey(f.Ana);
        f.SetState("ABERTA");

        Assert.Throws<ElectionLockedException>(() => Service(f).Regenerate(f.Ana));
        Assert.NotNull(Service(f).GetOrCreateKey(f.Ana));
    }
}
