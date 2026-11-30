using Urna.Core.Audit;
using Urna.Core.Security;
using Urna.Core.Users;

namespace Urna.Core.Tests;

public class AuditServiceTests
{
    private static AuditService Service(ElectionFixture f) => new(f.Vault, f.Users);

    [Fact]
    public void Master_and_auditor_can_read_the_log_without_writing_to_it()
    {
        using var f = new ElectionFixture();
        Session auditor = f.LoginAuditor();
        AuditService audit = Service(f);

        long before = f.Vault.Log.Read().Count;
        IReadOnlyList<LogEntry> asMaster = audit.List(f.Ana);
        IReadOnlyList<LogEntry> asAuditor = audit.List(auditor);

        Assert.Equal(before, asMaster.Count);
        Assert.Equal(before, asAuditor.Count);
        Assert.Equal(before, f.Vault.Log.Read().Count);
    }

    [Fact]
    public void Mesario_cannot_read_or_verify_the_log_and_the_denial_is_logged()
    {
        using var f = new ElectionFixture();
        Session mesario = f.LoginMesario();
        AuditService audit = Service(f);

        Assert.Throws<AccessDeniedException>(() => audit.List(mesario));
        Assert.Throws<AccessDeniedException>(() => audit.Verify(mesario));
        Assert.Equal(2, f.LogCount("ACESSO_NEGADO"));
    }

    [Fact]
    public void Verify_records_the_request_and_reports_a_valid_chain()
    {
        using var f = new ElectionFixture();
        AuditService audit = Service(f);

        LogVerification result = audit.Verify(f.Ana);

        Assert.True(result.Ok);
        Assert.Equal(1, f.LogCount("LOG_VERIFICADO"));
        Assert.Equal(f.Vault.Log.Read().Count, result.Count);
        Assert.Equal(f.Vault.Log.HeadHash(), result.HeadHash);
    }

    [Fact]
    public void Verify_reports_the_first_bad_entry_when_the_chain_was_tampered_with()
    {
        using var f = new ElectionFixture();
        AuditService audit = Service(f);
        f.Vault.Log.Append("ana", "TESTE", "um");
        f.Vault.Log.Append("ana", "TESTE", "dois");

        TestVault.Exec(f.Vault, "DROP TRIGGER log_auditoria_sem_update;");
        TestVault.Exec(f.Vault, "UPDATE log_auditoria SET detalhes = 'alterado' WHERE seq = 2;");

        LogVerification result = audit.Verify(f.Ana);

        Assert.False(result.Ok);
        Assert.Equal(2L, result.FirstBadSeq);
    }
}
