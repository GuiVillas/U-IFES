using System.Text;
using Urna.Core.Elections;
using Urna.Core.Users;
using Urna.Core.Voters;

namespace Urna.Core.Tests;

public class VoterServiceTests
{
    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes(string.Join("\r\n", lines));

    // ------------------------------------------------------------------ cadastro manual

    [Fact]
    public void Master_creates_a_voter_with_a_normalized_registration()
    {
        using var env = new ElectionFixture();

        VoterInfo voter = env.Voters.Create(env.Ana, " 12341qwwer1234 ", " Maria ", "3A");

        Assert.Equal("12341QWWER1234", voter.Registration);
        Assert.Equal("Maria", voter.Name);
        Assert.Equal("3A", voter.Turma);
        Assert.Equal(VoterOrigin.Manual, voter.Origin);
        Assert.Equal(VoterStatus.Eligible, voter.Status);
        Assert.Null(voter.Justification);
        Assert.Equal(1, env.LogCount("ELEITOR_CADASTRADO"));
    }

    [Fact]
    public void Only_the_registration_is_required()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");

        Assert.Null(voter.Name);
        Assert.Null(voter.Turma);
        Assert.Empty(voter.Extras);
    }

    [Fact]
    public void Duplicate_registration_is_rejected_ignoring_case()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "ABC123");

        Assert.Throws<InvalidOperationException>(() => env.Voters.Create(env.Ana, "abc123"));
        Assert.Equal(1, env.VoterCount());
    }

    [Fact]
    public void Invalid_data_creates_nothing()
    {
        using var env = new ElectionFixture();

        Assert.Throws<ArgumentException>(() => env.Voters.Create(env.Ana, "A B"));
        Assert.Throws<ArgumentException>(() => env.Voters.Create(env.Ana, "AB"));
        Assert.Throws<ArgumentException>(() => env.Voters.Create(env.Ana, "ABC123", new string('n', 101)));
        Assert.Throws<ArgumentException>(() => env.Voters.Create(env.Ana, "ABC123", null, new string('t', 31)));
        Assert.Equal(0, env.VoterCount());
    }

    // ------------------------------------------------------------------ editar, aptidão, remover

    [Fact]
    public void Update_changes_name_and_turma_but_not_the_registration()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123", "Antigo", "1A");

        VoterInfo updated = env.Voters.Update(env.Ana, voter.Id, "Novo", null);

        Assert.Equal("ABC123", updated.Registration);
        Assert.Equal("Novo", updated.Name);
        Assert.Null(updated.Turma);
        Assert.Equal(1, env.LogCount("ELEITOR_ALTERADO"));
        Assert.Throws<InvalidOperationException>(() => env.Voters.Update(env.Ana, 9999, "X", null));
    }

    [Fact]
    public void Voter_can_be_marked_ineligible_and_back()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");

        env.Voters.SetEligible(env.Ana, voter.Id, false);
        Assert.Equal(VoterStatus.Ineligible, env.Voters.Get(env.Ana, voter.Id)!.Status);

        env.Voters.SetEligible(env.Ana, voter.Id, true);
        Assert.Equal(VoterStatus.Eligible, env.Voters.Get(env.Ana, voter.Id)!.Status);
        Assert.Equal(2, env.LogCount("ELEITOR_APTIDAO"));
    }

    [Theory]
    [InlineData("LIBERADO")]
    [InlineData("VOTOU")]
    public void Released_or_voted_voters_cannot_change_eligibility(string status)
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");
        TestVault.Exec(env.Vault, $"UPDATE eleitor SET status = '{status}' WHERE id = {voter.Id};");

        Assert.Throws<InvalidOperationException>(() => env.Voters.SetEligible(env.Ana, voter.Id, false));
    }

    [Fact]
    public void Delete_removes_the_voter()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");

        env.Voters.Delete(env.Ana, voter.Id);

        Assert.Null(env.Voters.Get(env.Ana, voter.Id));
        Assert.Equal(0, env.VoterCount());
        Assert.Equal(1, env.LogCount("ELEITOR_REMOVIDO"));
        Assert.Throws<InvalidOperationException>(() => env.Voters.Delete(env.Ana, voter.Id));
        env.Voters.Create(env.Ana, "ABC123"); // a matrícula fica livre de novo
    }

    // ------------------------------------------------------------------ importação

    [Fact]
    public void Preview_does_not_write_anything()
    {
        using var env = new ElectionFixture();

        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula;nome", "ABC123;Ana", "ABC124;Bia"));

        Assert.Equal(2, preview.ValidCount);
        Assert.Equal(0, env.VoterCount());
        Assert.Equal(0, env.LogCount("ELEITORES_IMPORTADOS"));
    }

    [Fact]
    public void Commit_imports_only_the_valid_rows()
    {
        using var env = new ElectionFixture();
        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv(
            "matricula;nome;turma;curso",
            "AAA111;Ana;1A;Informática",
            "BBB222;Bia;1B;",
            "CCC333;Caio;1C;Edificações",
            "X;Inválida;1D;",
            "aaa111;Repetida;1E;"));

        Assert.Equal(3, preview.ValidCount);
        Assert.Equal(2, preview.ErrorCount);

        ImportResult result = env.Voters.CommitImport(env.Ana, preview);

        Assert.Equal(3, result.Imported);
        Assert.Equal(0, result.SkippedAlreadyRegistered);
        Assert.Equal(2, result.NotImportedBecauseOfErrors);
        Assert.Equal(3, env.VoterCount());

        VoterInfo ana = env.Voters.FindByRegistration(env.Ana, "aaa111")!;
        Assert.Equal(VoterOrigin.Imported, ana.Origin);
        Assert.Equal("Ana", ana.Name);
        Assert.Equal("1A", ana.Turma);
        Assert.Equal("Informática", ana.Extras["curso"]);
        Assert.Empty(env.Voters.FindByRegistration(env.Ana, "BBB222")!.Extras);
    }

    [Fact]
    public void Import_log_has_counts_but_no_registrations()
    {
        using var env = new ElectionFixture();
        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula", "ABC123", "ABC124", "ZZ"));
        env.Voters.CommitImport(env.Ana, preview);

        var entry = Assert.Single(env.Vault.Log.Read(), e => e.Acao == "ELEITORES_IMPORTADOS");
        Assert.Contains("Importados: 2", entry.Detalhes);
        Assert.Contains("erro não importadas: 1", entry.Detalhes);
        Assert.DoesNotContain("ABC123", entry.Detalhes);
        Assert.True(env.Vault.Log.Verify().Ok);
    }

    [Fact]
    public void Reimporting_the_same_file_changes_nothing()
    {
        using var env = new ElectionFixture();
        byte[] file = Csv("matricula;nome", "ABC123;Ana", "ABC124;Bia");
        env.Voters.CommitImport(env.Ana, env.Voters.PreviewImport(env.Ana, file));

        ImportPreview second = env.Voters.PreviewImport(env.Ana, file);

        Assert.Equal(0, second.ValidCount);
        Assert.Equal(2, second.AlreadyRegisteredCount);
        Assert.False(second.HasErrors);

        ImportResult result = env.Voters.CommitImport(env.Ana, second);
        Assert.Equal(0, result.Imported);
        Assert.Equal(2, env.VoterCount());
    }

    [Fact]
    public void Existing_voters_are_not_overwritten_by_an_import()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "ABC123", "Nome Original", "9Z");

        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula;nome;turma", "ABC123;Outro Nome;1A"));
        env.Voters.CommitImport(env.Ana, preview);

        VoterInfo voter = env.Voters.FindByRegistration(env.Ana, "ABC123")!;
        Assert.Equal("Nome Original", voter.Name);
        Assert.Equal("9Z", voter.Turma);
    }

    [Fact]
    public void Voter_added_between_preview_and_commit_is_skipped()
    {
        using var env = new ElectionFixture();
        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula", "ABC123", "ABC124"));

        env.Voters.Create(env.Ana, "ABC123");
        ImportResult result = env.Voters.CommitImport(env.Ana, preview);

        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.SkippedAlreadyRegistered);
        Assert.Equal(2, env.VoterCount());
    }

    [Fact]
    public void Commit_is_all_or_nothing()
    {
        using var env = new ElectionFixture();
        var forged = new ImportPreview(
            2,
            new[]
            {
                new ImportRow(1, "GOOD123", null, null, new Dictionary<string, string>()),
                new ImportRow(2, "BAD REG", null, null, new Dictionary<string, string>()),
            },
            Array.Empty<ImportProblem>());

        Assert.Throws<ArgumentException>(() => env.Voters.CommitImport(env.Ana, forged));

        Assert.Equal(0, env.VoterCount());
        Assert.Equal(0, env.LogCount("ELEITORES_IMPORTADOS"));
    }

    [Fact]
    public void Unreadable_file_is_reported_as_invalid_data()
    {
        using var env = new ElectionFixture();
        Assert.Throws<InvalidDataException>(() => env.Voters.PreviewImport(env.Ana, Csv("nome;turma", "Ana;1A")));
        Assert.Throws<InvalidDataException>(() => env.Voters.PreviewImport(env.Ana, []));
    }

    // ------------------------------------------------------------------ inclusão na hora

    [Fact]
    public void On_site_add_is_not_possible_during_preparation()
    {
        using var env = new ElectionFixture();
        Assert.Throws<InvalidOperationException>(() => env.Voters.AddOnSite(env.Ana, "ABC123"));
        Assert.Equal(0, env.VoterCount());
    }

    [Fact]
    public void On_site_add_works_while_the_election_is_open()
    {
        using var env = new ElectionFixture();
        env.SetState("ABERTA");

        VoterInfo voter = env.Voters.AddOnSite(env.Ana, "abc123", "Maria", "3A", "Aluno transferido, não constava na lista");

        Assert.Equal("ABC123", voter.Registration);
        Assert.Equal(VoterOrigin.OnSite, voter.Origin);
        Assert.Equal(VoterStatus.Eligible, voter.Status);
        Assert.Equal("Aluno transferido, não constava na lista", voter.Justification);

        var entry = Assert.Single(env.Vault.Log.Read(), e => e.Acao == "ELEITOR_NA_HORA");
        Assert.Contains("ABC123", entry.Detalhes);
        Assert.Contains("transferido", entry.Detalhes);
        Assert.Equal("ana", entry.Usuario);
    }

    [Fact]
    public void On_site_justification_is_optional()
    {
        using var env = new ElectionFixture();
        env.SetState("ABERTA");

        VoterInfo a = env.Voters.AddOnSite(env.Ana, "ABC123");
        VoterInfo b = env.Voters.AddOnSite(env.Ana, "ABC124", null, null, "   ");

        Assert.Null(a.Justification);
        Assert.Null(b.Justification);
        Assert.Contains(env.Vault.Log.Read(), e => e.Acao == "ELEITOR_NA_HORA" && e.Detalhes.Contains("não informada"));
    }

    [Fact]
    public void On_site_add_rejects_duplicates_and_bad_data()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "ABC123");
        env.SetState("ABERTA");

        Assert.Throws<InvalidOperationException>(() => env.Voters.AddOnSite(env.Ana, "abc123"));
        Assert.Throws<ArgumentException>(() => env.Voters.AddOnSite(env.Ana, "A B"));
        Assert.Throws<ArgumentException>(() => env.Voters.AddOnSite(env.Ana, "ABC999", null, null, new string('j', 301)));
        Assert.Equal(1, env.VoterCount());
    }

    [Fact]
    public void On_site_add_respects_the_setting()
    {
        using var env = new ElectionFixture();
        env.Settings.SetAllowOnSiteAdd(env.Ana, false);
        env.SetState("ABERTA");

        Assert.Throws<InvalidOperationException>(() => env.Voters.AddOnSite(env.Ana, "ABC123"));
        Assert.Equal(0, env.VoterCount());
    }

    [Theory]
    [InlineData("ENCERRADA")]
    [InlineData("APURADA")]
    public void On_site_add_is_closed_after_voting_ends(string state)
    {
        using var env = new ElectionFixture();
        env.SetState(state);
        Assert.Throws<InvalidOperationException>(() => env.Voters.AddOnSite(env.Ana, "ABC123"));
    }

    [Fact]
    public void Open_election_locks_everything_except_on_site_add()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");
        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula", "ABC124"));
        byte[] file = Csv("matricula", "ABC125");
        env.SetState("ABERTA");

        Assert.Throws<ElectionLockedException>(() => env.Voters.Create(env.Ana, "ABC126"));
        Assert.Throws<ElectionLockedException>(() => env.Voters.Update(env.Ana, voter.Id, "X", null));
        Assert.Throws<ElectionLockedException>(() => env.Voters.SetEligible(env.Ana, voter.Id, false));
        Assert.Throws<ElectionLockedException>(() => env.Voters.Delete(env.Ana, voter.Id));
        Assert.Throws<ElectionLockedException>(() => env.Voters.PreviewImport(env.Ana, file));
        Assert.Throws<ElectionLockedException>(() => env.Voters.CommitImport(env.Ana, preview));

        // Leitura e inclusão na hora continuam.
        Assert.Single(env.Voters.Search(env.Ana));
        Assert.Equal(1, env.Voters.GetCounts(env.Ana).Total);
        env.Voters.AddOnSite(env.Ana, "ABC127");
        Assert.Equal(2, env.VoterCount());
    }

    // ------------------------------------------------------------------ permissões

    [Fact]
    public void Mesario_and_auditor_cannot_touch_the_voter_list()
    {
        using var env = new ElectionFixture();
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC123");
        ImportPreview preview = env.Voters.PreviewImport(env.Ana, Csv("matricula", "ABC124"));
        byte[] file = Csv("matricula", "ABC125");
        var mesario = env.LoginMesario();
        var auditor = env.LoginAuditor();

        foreach (var session in new[] { mesario, auditor })
        {
            Assert.Throws<AccessDeniedException>(() => env.Voters.Create(session, "ABC200"));
            Assert.Throws<AccessDeniedException>(() => env.Voters.Update(session, voter.Id, "X", null));
            Assert.Throws<AccessDeniedException>(() => env.Voters.SetEligible(session, voter.Id, false));
            Assert.Throws<AccessDeniedException>(() => env.Voters.Delete(session, voter.Id));
            Assert.Throws<AccessDeniedException>(() => env.Voters.PreviewImport(session, file));
            Assert.Throws<AccessDeniedException>(() => env.Voters.CommitImport(session, preview));
            Assert.Throws<AccessDeniedException>(() => env.Voters.Get(session, voter.Id));
            Assert.Throws<AccessDeniedException>(() => env.Voters.FindByRegistration(session, "ABC123"));
            Assert.Throws<AccessDeniedException>(() => env.Voters.Search(session));
            Assert.Throws<AccessDeniedException>(() => env.Voters.GetCounts(session));
            Assert.Throws<AccessDeniedException>(() => env.Voters.AddOnSite(session, "ABC300"));
        }

        Assert.Equal(1, env.VoterCount());
        Assert.Equal(22, env.LogCount("ACESSO_NEGADO"));
    }

    // ------------------------------------------------------------------ consulta

    [Fact]
    public void Counts_by_status_and_origin()
    {
        using var env = new ElectionFixture();
        VoterInfo a = env.Voters.Create(env.Ana, "AAA111");
        VoterInfo b = env.Voters.Create(env.Ana, "BBB222");
        VoterInfo c = env.Voters.Create(env.Ana, "CCC333");
        VoterInfo d = env.Voters.Create(env.Ana, "DDD444");
        env.Voters.SetEligible(env.Ana, d.Id, false);
        TestVault.Exec(env.Vault, $"UPDATE eleitor SET status = 'LIBERADO' WHERE id = {b.Id};");
        TestVault.Exec(env.Vault, $"UPDATE eleitor SET status = 'VOTOU' WHERE id = {c.Id};");

        VoterCounts counts = env.Voters.GetCounts(env.Ana);
        Assert.Equal(new VoterCounts(4, 1, 1, 1, 1, 0), counts);
        Assert.NotNull(a);

        env.SetState("ABERTA");
        env.Voters.AddOnSite(env.Ana, "EEE555");
        Assert.Equal(new VoterCounts(5, 2, 1, 1, 1, 1), env.Voters.GetCounts(env.Ana));
    }

    [Fact]
    public void Search_by_registration_or_name_is_sorted_and_limited()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "CCC333", "Carla");
        env.Voters.Create(env.Ana, "AAA111", "Maria Souza");
        env.Voters.Create(env.Ana, "BBB222", "João");
        env.Voters.Create(env.Ana, "MMM999", "Marcos");

        Assert.Equal(new[] { "AAA111", "BBB222", "CCC333", "MMM999" },
            env.Voters.Search(env.Ana).Select(v => v.Registration).ToArray());
        Assert.Equal(new[] { "AAA111" }, env.Voters.Search(env.Ana, "souza").Select(v => v.Registration).ToArray());
        Assert.Equal(new[] { "BBB222" }, env.Voters.Search(env.Ana, "bbb").Select(v => v.Registration).ToArray());
        Assert.Equal(new[] { "AAA111", "MMM999" },
            env.Voters.Search(env.Ana, "mar").Select(v => v.Registration).ToArray());
        Assert.Equal(2, env.Voters.Search(env.Ana, null, 2).Count);
        Assert.Empty(env.Voters.Search(env.Ana, "inexistente"));
    }

    [Fact]
    public void Search_treats_wildcards_as_plain_text()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "ABC_123");
        env.Voters.Create(env.Ana, "ABCX123");

        Assert.Equal(new[] { "ABC_123" }, env.Voters.Search(env.Ana, "ABC_").Select(v => v.Registration).ToArray());
        Assert.Empty(env.Voters.Search(env.Ana, "%"));
    }

    [Fact]
    public void FindByRegistration_ignores_case_and_returns_null_for_bad_input()
    {
        using var env = new ElectionFixture();
        env.Voters.Create(env.Ana, "ABC123", "Ana");

        Assert.Equal("Ana", env.Voters.FindByRegistration(env.Ana, "abc123")!.Name);
        Assert.Null(env.Voters.FindByRegistration(env.Ana, "ZZZ999"));
        Assert.Null(env.Voters.FindByRegistration(env.Ana, "A B"));
        Assert.Null(env.Voters.FindByRegistration(env.Ana, ""));
    }

    [Fact]
    public void Audit_chain_stays_valid_after_all_these_operations()
    {
        using var env = new ElectionFixture();
        env.Voters.CommitImport(env.Ana, env.Voters.PreviewImport(env.Ana, Csv("matricula", "ABC123", "ABC124")));
        VoterInfo voter = env.Voters.Create(env.Ana, "ABC125");
        env.Voters.Update(env.Ana, voter.Id, "Nome", "1A");
        env.Voters.SetEligible(env.Ana, voter.Id, false);
        env.Voters.Delete(env.Ana, voter.Id);
        env.SetState("ABERTA");
        env.Voters.AddOnSite(env.Ana, "ABC126", null, null, "teste");

        Assert.True(env.Vault.Log.Verify().Ok);
    }
}
