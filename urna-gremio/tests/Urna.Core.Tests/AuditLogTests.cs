using Microsoft.Data.Sqlite;
using Urna.Core.Storage;

namespace Urna.Core.Tests;

public class AuditLogTests
{
    [Fact]
    public void New_election_has_a_single_valid_installation_entry()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        var result = vault.Log.Verify();
        Assert.True(result.Ok);
        Assert.Equal(1, result.Count);
        Assert.Equal("INSTALACAO", vault.Log.Read()[0].Acao);
    }

    [Fact]
    public void Appended_entries_are_chained_and_verify()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        for (int i = 0; i < 5; i++)
            vault.Log.Append("ana", "TESTE", $"evento {i}");

        var result = vault.Log.Verify();
        Assert.True(result.Ok);
        Assert.Equal(6, result.Count);

        var entries = vault.Log.Read();
        for (int i = 1; i < entries.Count; i++)
            Assert.Equal(entries[i - 1].Hash, entries[i].HashAnterior);
    }

    [Fact]
    public void Entries_use_the_injected_clock_in_utc()
    {
        using var dir = new TempDir();
        var fixedTime = new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.FromHours(-3));
        using ElectionVault vault = TestVault.Create(dir.Dir, () => fixedTime);

        var entry = vault.Log.Append("ana", "TESTE");
        Assert.Equal("2026-11-15T15:00:00.0000000Z", entry.DataHora);
    }

    [Fact]
    public void Modified_entry_is_detected()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);
        vault.Log.Append("ana", "TESTE", "original");
        vault.Log.Append("ana", "TESTE", "outro");

        // Quem tem a chave ainda pode derrubar o gatilho; a cadeia de hash precisa pegar a alteração.
        TestVault.Exec(vault, "DROP TRIGGER log_auditoria_sem_update;");
        TestVault.Exec(vault, "UPDATE log_auditoria SET detalhes = 'alterado' WHERE seq = 2;");

        var result = vault.Log.Verify();
        Assert.False(result.Ok);
        Assert.Equal(2L, result.FirstBadSeq);
    }

    [Fact]
    public void Deleted_middle_entry_is_detected()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);
        for (int i = 0; i < 4; i++)
            vault.Log.Append("ana", "TESTE", $"evento {i}");

        TestVault.Exec(vault, "DROP TRIGGER log_auditoria_sem_delete;");
        TestVault.Exec(vault, "DELETE FROM log_auditoria WHERE seq = 3;");

        var result = vault.Log.Verify();
        Assert.False(result.Ok);
        Assert.Equal(3L, result.FirstBadSeq);
    }

    [Fact]
    public void Triggers_block_update_and_delete()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        Assert.Throws<SqliteException>(() =>
            TestVault.Exec(vault, "UPDATE log_auditoria SET detalhes = 'x' WHERE seq = 1;"));
        Assert.Throws<SqliteException>(() =>
            TestVault.Exec(vault, "DELETE FROM log_auditoria WHERE seq = 1;"));
        Assert.True(vault.Log.Verify().Ok);
    }

    [Fact]
    public void Removing_only_the_last_entry_is_caught_by_the_recorded_head_hash()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);
        vault.Log.Append("ana", "TESTE", "um");
        vault.Log.Append("ana", "ENCERRAMENTO", "dois");
        string headWrittenInTheMinutes = vault.Log.HeadHash();

        TestVault.Exec(vault, "DROP TRIGGER log_auditoria_sem_delete;");
        TestVault.Exec(vault, "DELETE FROM log_auditoria WHERE seq = 3;");

        // A cadeia continua consistente (limitação conhecida)...
        Assert.True(vault.Log.Verify().Ok);
        // ...mas o hash anotado em ata não bate mais.
        Assert.NotEqual(headWrittenInTheMinutes, vault.Log.HeadHash());
    }

    [Fact]
    public void Reopening_adds_an_unlock_entry_and_the_chain_stays_valid()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        using ElectionVault reopened = ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw2);
        var entries = reopened.Log.Read();

        Assert.Equal(2, entries.Count);
        Assert.Equal("DESBLOQUEIO", entries[1].Acao);
        Assert.True(reopened.Log.Verify().Ok);
    }

    [Fact]
    public void Log_never_contains_the_master_passwords()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        foreach (var entry in vault.Log.Read())
        {
            Assert.DoesNotContain(TestVault.Pw1, entry.Detalhes);
            Assert.DoesNotContain(TestVault.Pw2, entry.Detalhes);
        }
    }

    [Fact]
    public void Append_requires_user_and_action()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        Assert.ThrowsAny<ArgumentException>(() => vault.Log.Append("", "ACAO"));
        Assert.ThrowsAny<ArgumentException>(() => vault.Log.Append("ana", " "));
    }
}
