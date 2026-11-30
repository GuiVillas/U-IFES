using Urna.Core.Elections;
using Urna.Core.Users;

namespace Urna.Core.Tests;

public class ElectionSettingsServiceTests
{
    [Fact]
    public void Defaults_match_the_plan()
    {
        using var env = new ElectionFixture();
        ElectionSettings s = env.Settings.Get();

        Assert.Equal("Grêmio Teste", s.Name);
        Assert.Equal(ElectionState.Preparation, s.State);
        Assert.True(s.ShowVoterName);
        Assert.True(s.AllowOnSiteAdd);
        Assert.Equal(2, s.BallotDigits);
        Assert.True(s.AllowBlankVote);
    }

    [Fact]
    public void Blank_vote_is_always_enabled_and_cannot_be_turned_off()
    {
        using var env = new ElectionFixture();
        Assert.True(env.Settings.Get().AllowBlankVote);

        // A regra da comissão (branco = oposição) exige o botão sempre disponível: o próprio banco impede desligar.
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            TestVault.Exec(env.Vault, "UPDATE eleicao SET permitir_voto_branco = 0 WHERE id = 1;"));
        Assert.True(env.Settings.Get().AllowBlankVote);
    }

    [Fact]
    public void Voter_name_and_on_site_flags_can_be_changed()
    {
        using var env = new ElectionFixture();

        env.Settings.SetShowVoterName(env.Ana, false);
        env.Settings.SetAllowOnSiteAdd(env.Ana, false);

        ElectionSettings s = env.Settings.Get();
        Assert.False(s.ShowVoterName);
        Assert.False(s.AllowOnSiteAdd);
    }

    [Fact]
    public void Only_masters_can_change_settings()
    {
        using var env = new ElectionFixture();
        var mesario = env.LoginMesario();
        var auditor = env.LoginAuditor();

        foreach (var session in new[] { mesario, auditor })
        {
            Assert.Throws<AccessDeniedException>(() => env.Settings.SetShowVoterName(session, false));
            Assert.Throws<AccessDeniedException>(() => env.Settings.SetAllowOnSiteAdd(session, false));
            Assert.Throws<AccessDeniedException>(() => env.Settings.SetBallotDigits(session, 3));
        }

        ElectionSettings s = env.Settings.Get();
        Assert.True(s.AllowBlankVote);
        Assert.True(s.ShowVoterName);
        Assert.True(s.AllowOnSiteAdd);
        Assert.Equal(2, s.BallotDigits);
    }

    [Theory]
    [InlineData("ABERTA")]
    [InlineData("ENCERRADA")]
    [InlineData("APURADA")]
    public void Settings_are_locked_after_preparation(string state)
    {
        using var env = new ElectionFixture();
        env.SetState(state);

        Assert.Throws<ElectionLockedException>(() => env.Settings.SetShowVoterName(env.Ana, false));
        Assert.Throws<ElectionLockedException>(() => env.Settings.SetAllowOnSiteAdd(env.Ana, false));
        Assert.Throws<ElectionLockedException>(() => env.Settings.SetBallotDigits(env.Ana, 3));

        Assert.True(env.Settings.Get().AllowBlankVote); // leitura continua
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void Valid_digit_counts_are_accepted(int digits)
    {
        using var env = new ElectionFixture();
        env.Settings.SetBallotDigits(env.Ana, digits);
        Assert.Equal(digits, env.Settings.Get().BallotDigits);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-1)]
    public void Invalid_digit_counts_are_rejected(int digits)
    {
        using var env = new ElectionFixture();
        Assert.ThrowsAny<ArgumentException>(() => env.Settings.SetBallotDigits(env.Ana, digits));
        Assert.Equal(2, env.Settings.Get().BallotDigits);
    }

    [Fact]
    public void Digits_cannot_change_while_slates_exist()
    {
        using var env = new ElectionFixture();
        var slate = env.Slates.Create(env.Ana, "01", "Chapa");

        Assert.Throws<InvalidOperationException>(() => env.Settings.SetBallotDigits(env.Ana, 3));
        Assert.Equal(2, env.Settings.Get().BallotDigits);

        env.Slates.Delete(env.Ana, slate.Id);
        env.Settings.SetBallotDigits(env.Ana, 3);
        Assert.Equal(3, env.Settings.Get().BallotDigits);
    }

    [Fact]
    public void Audit_chain_stays_valid_after_configuration_changes()
    {
        using var env = new ElectionFixture();
        env.Settings.SetShowVoterName(env.Ana, false);
        env.Settings.SetBallotDigits(env.Ana, 3);

        Assert.True(env.Vault.Log.Verify().Ok);
    }
}
