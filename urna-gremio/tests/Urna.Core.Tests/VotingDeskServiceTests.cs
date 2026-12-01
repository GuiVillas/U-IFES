using Urna.Core.Elections;
using Urna.Core.Security;
using Urna.Core.Users;
using Urna.Core.Voters;

namespace Urna.Core.Tests;

public class VotingDeskServiceTests
{
    private static VotingDeskService Desk(ElectionFixture f) => new(f.Vault, f.Users, f.Clock.Get);

    private static ElectionLifecycleService Lifecycle(ElectionFixture f) => new(f.Vault, f.Users);

    /// <summary>Uma chapa e três eleitores: A001 (apto, com nome), A002 (inapto) e A003 (apto).</summary>
    private static void Prepare(ElectionFixture f)
    {
        f.Slates.Create(f.Ana, "01", "Chapa Um");
        f.Voters.Create(f.Ana, "A001", "Maria Silva", "3A");
        VoterInfo inapto = f.Voters.Create(f.Ana, "A002", "Joao Souza", "3B");
        f.Voters.SetEligible(f.Ana, inapto.Id, false);
        f.Voters.Create(f.Ana, "A003");
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);
    }

    private static ElectionFixture OpenElection()
    {
        var f = new ElectionFixture();
        Prepare(f);
        Lifecycle(f).Open(f.Ana, TestVault.Pw1, TestVault.Pw2);
        return f;
    }

    private static VoterStatus StatusOf(ElectionFixture f, string registration) =>
        f.Voters.FindByRegistration(f.Ana, registration)!.Status;

    [Fact]
    public void Open_needs_a_slate_and_an_eligible_voter_and_locks_the_registrations()
    {
        using var f = new ElectionFixture();
        ElectionLifecycleService lifecycle = Lifecycle(f);

        Assert.Throws<InvalidOperationException>(() => lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2));
        f.Slates.Create(f.Ana, "01", "Chapa Um");
        Assert.Throws<InvalidOperationException>(() => lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2));
        f.Voters.Create(f.Ana, "A001");
        f.Keys.Generate(f.Ana, TestVault.Pw1, TestVault.Pw2);

        lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2);

        Assert.Equal(ElectionState.Open, f.Settings.Get().State);
        Assert.Equal(1, f.LogCount("ELEICAO_ABERTA"));
        Assert.Throws<ElectionLockedException>(() => f.Voters.Create(f.Ana, "A999"));
        Assert.Throws<InvalidOperationException>(() => lifecycle.Open(f.Ana, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void Only_masters_can_open_and_close()
    {
        using var f = new ElectionFixture();
        Prepare(f);
        Session mesario = f.LoginMesario();

        Assert.Throws<AccessDeniedException>(() => Lifecycle(f).Open(mesario, TestVault.Pw1, TestVault.Pw2));
        Assert.Throws<AccessDeniedException>(() => Lifecycle(f).Close(mesario, TestVault.Pw1, TestVault.Pw2));
        Assert.Equal(ElectionState.Preparation, f.Settings.Get().State);
    }

    [Fact]
    public void Lookup_before_the_election_is_open_says_so()
    {
        using var f = new ElectionFixture();
        Prepare(f);
        Session mesario = f.LoginMesario();

        Assert.Equal(DeskOutcome.ElectionNotOpen, Desk(f).Lookup(mesario, "A001").Outcome);
        Assert.Throws<InvalidOperationException>(() =>
            Desk(f).Approve(mesario, f.Voters.FindByRegistration(f.Ana, "A001")!.Id));
    }

    [Fact]
    public void Lookup_reports_each_situation()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        VotingDeskService desk = Desk(f);

        Assert.Equal(DeskOutcome.InvalidFormat, desk.Lookup(mesario, "@@").Outcome);
        Assert.Equal(DeskOutcome.NotFound, desk.Lookup(mesario, "ZZZ999").Outcome);
        Assert.Equal(DeskOutcome.Ineligible, desk.Lookup(mesario, "A002").Outcome);

        LookupResult ready = desk.Lookup(mesario, "a001");
        Assert.True(ready.IsReady);
        Assert.Equal("A001", ready.Voter!.Registration);

        desk.Approve(mesario, ready.Voter.Id);
        Assert.Equal(DeskOutcome.AlreadyReleased, desk.Lookup(mesario, "A001").Outcome);

        TestVault.Exec(f.Vault, "UPDATE eleitor SET status = 'VOTOU' WHERE matricula = 'A003';");
        Assert.Equal(DeskOutcome.AlreadyVoted, desk.Lookup(mesario, "A003").Outcome);
    }

    [Fact]
    public void Lookup_shows_the_student_data_only_when_the_option_is_on()
    {
        using var f = new ElectionFixture();
        Prepare(f);
        f.Settings.SetShowVoterName(f.Ana, false);
        Lifecycle(f).Open(f.Ana, TestVault.Pw1, TestVault.Pw2);
        Session mesario = f.LoginMesario();

        VoterInfo hidden = Desk(f).Lookup(mesario, "A001").Voter!;
        Assert.Null(hidden.Name);
        Assert.Null(hidden.Turma);
        Assert.Empty(hidden.Extras);
        Assert.Equal("A001", hidden.Registration);
    }

    [Fact]
    public void Lookup_shows_name_and_turma_by_default()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();

        VoterInfo shown = Desk(f).Lookup(mesario, "A001").Voter!;
        Assert.Equal("Maria Silva", shown.Name);
        Assert.Equal("3A", shown.Turma);
    }

    [Fact]
    public void Approve_releases_the_voter_once_and_logs_it()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;

        Desk(f).Approve(mesario, id);

        Assert.Equal(VoterStatus.Released, StatusOf(f, "A001"));
        Assert.Equal(1, f.LogCount("VOTO_APROVADO"));
        Assert.Throws<InvalidOperationException>(() => Desk(f).Approve(mesario, id));
        Assert.Equal(1, f.LogCount("VOTO_APROVADO"));
    }

    [Fact]
    public void Approve_rejects_ineligible_voters()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A002")!.Id;

        Assert.Throws<InvalidOperationException>(() => Desk(f).Approve(mesario, id));
        Assert.Equal(VoterStatus.Ineligible, StatusOf(f, "A002"));
    }

    [Fact]
    public void Masters_can_also_approve()
    {
        using var f = OpenElection();
        Desk(f).Approve(f.Ana, f.Voters.FindByRegistration(f.Ana, "A001")!.Id);
        Assert.Equal(VoterStatus.Released, StatusOf(f, "A001"));
    }

    [Fact]
    public void Auditor_cannot_use_the_desk()
    {
        using var f = OpenElection();
        Session auditor = f.LoginAuditor();

        Assert.Throws<AccessDeniedException>(() => Desk(f).Lookup(auditor, "A001"));
        Assert.Throws<AccessDeniedException>(() => Desk(f).GetCounts(auditor));
    }

    [Fact]
    public void Refuse_keeps_the_voter_eligible_and_logs_the_reason()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;

        Desk(f).Refuse(mesario, id, RefusalReason.NoDocument);
        Desk(f).Refuse(mesario, id, RefusalReason.Other, "Chegou sem a lista de turma");

        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
        var refusals = f.Vault.Log.Read().Where(e => e.Acao == "VOTO_RECUSADO").ToList();
        Assert.Equal(2, refusals.Count);
        Assert.Contains("Sem documento", refusals[0].Detalhes);
        Assert.Contains("Chegou sem a lista de turma", refusals[1].Detalhes);
    }

    [Fact]
    public void Refuse_with_other_reason_needs_a_note_and_notes_have_a_limit()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;

        Assert.Throws<ArgumentException>(() => Desk(f).Refuse(f.Ana, id, RefusalReason.Other, "  "));
        Assert.Throws<ArgumentException>(() =>
            Desk(f).Refuse(f.Ana, id, RefusalReason.NoDocument, new string('x', VotingDeskService.MaxNoteLength + 1)));
        Assert.Equal(0, f.LogCount("VOTO_RECUSADO"));
    }

    [Fact]
    public void Only_masters_can_cancel_a_release_and_it_needs_a_reason()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Desk(f).Approve(mesario, id);

        Assert.Throws<AccessDeniedException>(() => Desk(f).CancelRelease(mesario, id, "desistiu"));
        Assert.Throws<ArgumentException>(() => Desk(f).CancelRelease(f.Ana, id, " "));
        Assert.Equal(VoterStatus.Released, StatusOf(f, "A001"));

        Desk(f).CancelRelease(f.Ana, id, "Eleitor desistiu");

        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
        Assert.Equal(1, f.LogCount("LIBERACAO_CANCELADA"));
        Assert.Throws<InvalidOperationException>(() => Desk(f).CancelRelease(f.Ana, id, "de novo"));
    }

    [Fact]
    public void Counts_and_recent_events_work_for_the_mesario()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        VotingDeskService desk = Desk(f);
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        long other = f.Voters.FindByRegistration(f.Ana, "A003")!.Id;

        desk.Approve(mesario, id);
        desk.Refuse(mesario, other, RefusalReason.OtherStudent);

        VoterCounts counts = desk.GetCounts(mesario);
        Assert.Equal(3, counts.Total);
        Assert.Equal(1, counts.Eligible);
        Assert.Equal(1, counts.Released);
        Assert.Equal(1, counts.Ineligible);

        IReadOnlyList<DeskEvent> recent = desk.Recent(mesario);
        Assert.Equal(2, recent.Count);
        Assert.Equal("VOTO_RECUSADO", recent[0].Acao);
        Assert.Equal("VOTO_APROVADO", recent[1].Acao);
    }

    [Fact]
    public void Close_is_blocked_while_someone_is_released_and_stops_the_desk()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Desk(f).Approve(mesario, id);

        Assert.Throws<InvalidOperationException>(() => Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw2));

        Desk(f).CancelRelease(f.Ana, id, "Eleitor desistiu");
        Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw2);

        Assert.Equal(ElectionState.Closed, f.Settings.Get().State);
        Assert.Equal(1, f.LogCount("ELEICAO_ENCERRADA"));
        Assert.Equal(DeskOutcome.ElectionNotOpen, Desk(f).Lookup(mesario, "A001").Outcome);
        Assert.Throws<InvalidOperationException>(() => Desk(f).Approve(mesario, id));
    }

    [Fact]
    public void Approve_creates_a_ticket_valid_for_ten_minutes_without_voter_data()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;

        Release release = Desk(f).Approve(f.Ana, id);

        Assert.Equal(16, release.TicketId.Length);
        Assert.Equal(f.Clock.Now + TimeSpan.FromMinutes(10), release.ExpiresAt);
        Assert.Equal(1L, TestVault.Scalar<long>(f.Vault, "SELECT count(*) FROM liberacao WHERE situacao = 'ATIVA';"));
    }

    [Fact]
    public void CompleteVote_marks_the_voter_as_voted_once()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Release release = Desk(f).Approve(f.Ana, id);

        Assert.Equal(CompleteOutcome.Recorded, Desk(f).CompleteVote(release.TicketId));

        Assert.Equal(VoterStatus.Voted, StatusOf(f, "A001"));
        Assert.Equal(1, f.LogCount("VOTO_CONCLUIDO"));
        Assert.Equal(CompleteOutcome.NotActive, Desk(f).CompleteVote(release.TicketId));
        Assert.Equal(1, f.LogCount("VOTO_CONCLUIDO"));
        Assert.Equal(1, f.LogCount("VOTO_CONCLUIDO_CONFLITO"));
        Assert.Equal(VoterStatus.Voted, StatusOf(f, "A001"));
    }

    [Fact]
    public void CompleteVote_with_an_unknown_ticket_changes_nothing()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Desk(f).Approve(f.Ana, id);

        Assert.Equal(CompleteOutcome.UnknownTicket, Desk(f).CompleteVote(new byte[16]));

        Assert.Equal(VoterStatus.Released, StatusOf(f, "A001"));
        Assert.Equal(1, f.LogCount("VOTO_CONCLUIDO_CONFLITO"));
    }

    [Fact]
    public void AbortRelease_puts_the_voter_back_and_kills_the_ticket()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Release release = Desk(f).Approve(mesario, id);

        Desk(f).AbortRelease(mesario, release.TicketId, "Urna não respondeu");

        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
        Assert.Equal(1, f.LogCount("LIBERACAO_FALHOU"));
        Assert.Equal(CompleteOutcome.NotActive, Desk(f).CompleteVote(release.TicketId));
        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
    }

    [Fact]
    public void CancelRelease_returns_the_ticket_and_a_late_vote_is_not_counted()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Release release = Desk(f).Approve(f.Ana, id);

        byte[]? cancelled = Desk(f).CancelRelease(f.Ana, id, "Eleitor desistiu");

        Assert.Equal(release.TicketId, cancelled);
        Assert.Equal(CompleteOutcome.NotActive, Desk(f).CompleteVote(release.TicketId));
        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
    }

    [Fact]
    public void An_expired_release_is_explained_on_lookup_and_can_be_cancelled()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Desk(f).Approve(mesario, id);

        f.Clock.Advance(TimeSpan.FromMinutes(11));

        LookupResult result = Desk(f).Lookup(mesario, "A001");
        Assert.Equal(DeskOutcome.AlreadyReleased, result.Outcome);
        Assert.Contains("expirou", result.Message);

        Desk(f).CancelRelease(f.Ana, id, "Liberação expirada");
        Assert.Equal(VoterStatus.Eligible, StatusOf(f, "A001"));
    }

    [Fact]
    public void Close_is_allowed_after_everyone_released_has_voted()
    {
        using var f = OpenElection();
        long id = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        Release release = Desk(f).Approve(f.Ana, id);
        Desk(f).CompleteVote(release.TicketId);

        Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw2);

        Assert.Equal(ElectionState.Closed, f.Settings.Get().State);
        Assert.Equal(1, Desk(f).GetCounts(f.Ana).Voted);
    }

    [Fact]
    public void Open_and_close_need_the_passwords_of_both_masters_in_any_order()
    {
        using var f = new ElectionFixture();
        Prepare(f);

        CeremonyResult opened = Lifecycle(f).Open(f.Ana, TestVault.Pw2, TestVault.Pw1);

        Assert.Equal(ElectionState.Open, f.Settings.Get().State);
        Assert.Equal(f.Vault.Log.HeadHash(), opened.HeadHash);
        Assert.Equal(new[] { "ana", "bruno" }, new[] { opened.FirstMaster, opened.SecondMaster }.OrderBy(x => x));

        CeremonyResult closed = Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw2);
        Assert.Equal(ElectionState.Closed, f.Settings.Get().State);
        Assert.NotEqual(opened.HeadHash, closed.HeadHash);
    }

    [Theory]
    [InlineData("errada-um-1234", TestVault.Pw2)]
    [InlineData(TestVault.Pw1, "errada-dois-5678")]
    [InlineData(TestVault.Pw1, TestVault.Pw1)]
    [InlineData(TestVault.Pw2, TestVault.Pw2)]
    [InlineData("", "")]
    public void One_master_alone_or_a_wrong_password_cannot_open(string a, string b)
    {
        using var f = new ElectionFixture();
        Prepare(f);

        Assert.ThrowsAny<AuthenticationFailedException>(() => Lifecycle(f).Open(f.Ana, a, b));

        Assert.Equal(ElectionState.Preparation, f.Settings.Get().State);
        Assert.Equal(0, f.LogCount("ELEICAO_ABERTA"));
    }

    [Fact]
    public void One_master_alone_cannot_close_either()
    {
        using var f = OpenElection();

        Assert.ThrowsAny<AuthenticationFailedException>(() =>
            Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw1));

        Assert.Equal(ElectionState.Open, f.Settings.Get().State);
    }

    [Fact]
    public void Wrong_confirmation_passwords_lock_the_unrecognized_master_after_five_failures()
    {
        using var f = new ElectionFixture();
        Prepare(f);

        for (int i = 0; i < 4; i++)
            Assert.Throws<AuthenticationFailedException>(() => Lifecycle(f).Open(f.Ana, TestVault.Pw1, "errada-dois-5678"));

        Assert.Throws<AccountLockedException>(() => Lifecycle(f).Open(f.Ana, TestVault.Pw1, "errada-dois-5678"));
        Assert.Throws<AccountLockedException>(() => Lifecycle(f).Open(f.Ana, TestVault.Pw1, TestVault.Pw2));

        f.Clock.Advance(TimeSpan.FromMinutes(6));
        Lifecycle(f).Open(f.Ana, TestVault.Pw1, TestVault.Pw2);
        Assert.Equal(ElectionState.Open, f.Settings.Get().State);
    }

    [Fact]
    public void The_opening_log_names_both_masters_and_records_the_log_hash_but_no_password()
    {
        using var f = new ElectionFixture();
        Prepare(f);
        string headBefore = f.Vault.Log.HeadHash();

        Lifecycle(f).Open(f.Ana, TestVault.Pw1, TestVault.Pw2);

        string details = f.Vault.Log.Read().Single(e => e.Acao == "ELEICAO_ABERTA").Detalhes;
        Assert.Contains("ana", details);
        Assert.Contains("bruno", details);
        Assert.Contains(headBefore, details);
        Assert.DoesNotContain(TestVault.Pw1, details);
        Assert.DoesNotContain(TestVault.Pw2, details);
    }

    [Fact]
    public void A_mesario_cannot_start_the_confirmation()
    {
        using var f = new ElectionFixture();
        Prepare(f);
        Session mesario = f.LoginMesario();

        Assert.Throws<AccessDeniedException>(() =>
            Lifecycle(f).Open(mesario, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void CompleteAllReleasedManually_marks_released_voters_as_voted_and_allows_closing()
    {
        using var f = OpenElection();
        long id1 = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;
        long id3 = f.Voters.FindByRegistration(f.Ana, "A003")!.Id;
        Desk(f).Approve(f.Ana, id1);
        Desk(f).Approve(f.Ana, id3);

        (CeremonyResult ceremony, int updated) = Desk(f).CompleteAllReleasedManually(
            f.Ana, TestVault.Pw1, TestVault.Pw2, "Aviso da urna não chegou ao PC");

        Assert.Equal(2, updated);
        Assert.Equal(VoterStatus.Voted, StatusOf(f, "A001"));
        Assert.Equal(VoterStatus.Ineligible, StatusOf(f, "A002"));
        Assert.Equal(VoterStatus.Voted, StatusOf(f, "A003"));
        Assert.Equal(0L, TestVault.Scalar<long>(f.Vault, "SELECT count(*) FROM liberacao WHERE situacao = 'ATIVA';"));
        Assert.Equal(2L, TestVault.Scalar<long>(f.Vault, "SELECT count(*) FROM liberacao WHERE situacao = 'CONCLUIDA';"));
        Assert.Equal(f.Vault.Log.HeadHash(), ceremony.HeadHash);
        Assert.True(f.Vault.Log.Verify().Ok);

        string details = f.Vault.Log.Read().Single(e => e.Acao == "VOTOS_CONCLUIDOS_MANUAL").Detalhes;
        Assert.Contains("ana", details);
        Assert.Contains("bruno", details);
        Assert.Contains("2", details);
        Assert.DoesNotContain(TestVault.Pw1, details);
        Assert.DoesNotContain(TestVault.Pw2, details);

        Lifecycle(f).Close(f.Ana, TestVault.Pw1, TestVault.Pw2);
        Assert.Equal(ElectionState.Closed, f.Settings.Get().State);
    }

    [Fact]
    public void CompleteAllReleasedManually_requires_both_masters_permission_reason_and_released_voters()
    {
        using var f = OpenElection();
        Session mesario = f.LoginMesario();
        long id1 = f.Voters.FindByRegistration(f.Ana, "A001")!.Id;

        Assert.Throws<InvalidOperationException>(() =>
            Desk(f).CompleteAllReleasedManually(f.Ana, TestVault.Pw1, TestVault.Pw2, "Motivo"));

        Desk(f).Approve(f.Ana, id1);

        Assert.Throws<AccessDeniedException>(() =>
            Desk(f).CompleteAllReleasedManually(mesario, TestVault.Pw1, TestVault.Pw2, "Motivo"));
        Assert.Throws<ArgumentException>(() =>
            Desk(f).CompleteAllReleasedManually(f.Ana, TestVault.Pw1, TestVault.Pw2, "  "));
        Assert.ThrowsAny<AuthenticationFailedException>(() =>
            Desk(f).CompleteAllReleasedManually(f.Ana, TestVault.Pw1, TestVault.Pw1, "Motivo"));

        Assert.Equal(VoterStatus.Released, StatusOf(f, "A001"));
    }
}
