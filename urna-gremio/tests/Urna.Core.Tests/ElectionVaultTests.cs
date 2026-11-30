using Microsoft.Data.Sqlite;
using Urna.Core.Security;
using Urna.Core.Storage;

namespace Urna.Core.Tests;

public class ElectionVaultTests
{
    [Fact]
    public void Create_then_open_with_both_passwords_works()
    {
        using var dir = new TempDir();
        using (ElectionVault created = TestVault.Create(dir.Dir))
        {
            Assert.Equal(2L, TestVault.Scalar<long>(created, "SELECT count(*) FROM usuario WHERE perfil = 'MASTER';"));
            Assert.Equal("PREPARACAO", TestVault.Scalar<string>(created, "SELECT estado FROM eleicao WHERE id = 1;"));
            Assert.Equal("Grêmio Teste", TestVault.Scalar<string>(created, "SELECT nome FROM eleicao WHERE id = 1;"));
        }

        using ElectionVault reopened = ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw2);
        Assert.Equal(2L, TestVault.Scalar<long>(reopened, "SELECT count(*) FROM usuario;"));
    }

    [Fact]
    public void Defaults_match_the_plan()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        Assert.Equal(1L, TestVault.Scalar<long>(vault, "SELECT exibir_nome_mesario FROM eleicao;"));
        Assert.Equal(1L, TestVault.Scalar<long>(vault, "SELECT permitir_inclusao_na_hora FROM eleicao;"));
        Assert.Equal(2L, TestVault.Scalar<long>(vault, "SELECT digitos_chapa FROM eleicao;"));
    }

    [Theory]
    [InlineData("senha-errada-1234", TestVault.Pw2)]   // Master 1 errado
    [InlineData(TestVault.Pw1, "senha-errada-1234")]   // Master 2 errado
    [InlineData(TestVault.Pw2, TestVault.Pw1)]         // senhas trocadas de lugar
    [InlineData("errada-um-1234", "errada-dois-5678")] // as duas erradas
    public void Open_with_any_wrong_password_throws(string password1, string password2)
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        Assert.Throws<InvalidCredentialsException>(() => ElectionVault.Open(dir.Dir, password1, password2));
    }

    [Theory]
    [InlineData(TestVault.Pw1, TestVault.Pw2)]
    [InlineData(TestVault.Pw2, TestVault.Pw1)]
    public void OpenAnyOrder_accepts_the_two_passwords_in_either_order(string first, string second)
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        using ElectionVault vault = ElectionVault.OpenAnyOrder(dir.Dir, first, second);
        Assert.Equal(2L, TestVault.Scalar<long>(vault, "SELECT count(*) FROM usuario WHERE perfil = 'MASTER';"));
    }

    [Theory]
    [InlineData("errada-um-1234", TestVault.Pw2)]
    [InlineData(TestVault.Pw1, "errada-dois-5678")]
    [InlineData(TestVault.Pw1, TestVault.Pw1)]
    [InlineData(TestVault.Pw2, TestVault.Pw2)]
    [InlineData("errada-um-1234", "errada-dois-5678")]
    public void OpenAnyOrder_still_needs_both_correct_passwords(string first, string second)
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        Assert.Throws<InvalidCredentialsException>(() => ElectionVault.OpenAnyOrder(dir.Dir, first, second));
    }

    [Fact]
    public void Open_with_a_single_correct_password_is_not_enough()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        Assert.Throws<InvalidCredentialsException>(() => ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw1));
        Assert.Throws<InvalidCredentialsException>(() => ElectionVault.Open(dir.Dir, TestVault.Pw2, TestVault.Pw2));
    }

    [Fact]
    public void Database_file_is_not_readable_as_plain_sqlite()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        byte[] bytes = File.ReadAllBytes(Path.Combine(dir.Dir, ElectionVault.DbFileName));
        byte[] plainHeader = "SQLite format 3\0"u8.ToArray();

        Assert.False(bytes.AsSpan(0, 16).SequenceEqual(plainHeader));
        Assert.True(bytes.AsSpan().IndexOf("Grêmio Teste"u8) < 0);
        Assert.True(bytes.AsSpan().IndexOf("INSTALACAO"u8) < 0);
        Assert.True(bytes.AsSpan().IndexOf("argon2id"u8) < 0);
    }

    [Fact]
    public void Opening_without_a_key_fails()
    {
        SqliteBootstrap.EnsureInitialized();
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dir.Dir, ElectionVault.DbFileName),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };

        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
        Assert.Throws<SqliteException>(() => cmd.ExecuteScalar());
    }

    [Fact]
    public void Master_passwords_are_stored_only_as_argon2_hashes()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        string hash = TestVault.Scalar<string>(vault, "SELECT senha_hash FROM usuario WHERE login = 'ana';");
        Assert.StartsWith("argon2id$", hash);
        Assert.DoesNotContain(TestVault.Pw1, hash);
        Assert.True(PasswordHasher.Verify(TestVault.Pw1, hash));
        Assert.False(PasswordHasher.Verify(TestVault.Pw2, hash));
    }

    [Fact]
    public void Open_without_metadata_file_throws()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        File.Delete(Path.Combine(dir.Dir, ElectionVault.MetaFileName));
        Assert.Throws<FileNotFoundException>(() => ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void Open_with_corrupted_metadata_throws()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        File.WriteAllText(Path.Combine(dir.Dir, ElectionVault.MetaFileName), "isto não é json");
        Assert.Throws<InvalidDataException>(() => ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void Open_with_tampered_salt_cannot_unlock()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        string metaPath = Path.Combine(dir.Dir, ElectionVault.MetaFileName);
        VaultMeta meta = VaultMeta.Load(metaPath);
        meta.Salt1[0] ^= 0xFF;
        meta.Save(metaPath);

        Assert.Throws<InvalidCredentialsException>(() => ElectionVault.Open(dir.Dir, TestVault.Pw1, TestVault.Pw2));
    }

    [Fact]
    public void Create_in_a_folder_that_already_has_an_election_throws()
    {
        using var dir = new TempDir();
        using (TestVault.Create(dir.Dir))
        {
        }

        Assert.Throws<InvalidOperationException>(() => TestVault.Create(dir.Dir));
    }

    [Fact]
    public void Create_rejects_short_passwords()
    {
        using var dir = new TempDir();
        var shortPassword = new MasterSetup("Ana", "ana", "curta");
        Assert.ThrowsAny<ArgumentException>(() =>
            ElectionVault.Create(dir.Dir, "Teste", shortPassword, TestVault.Master2, KdfParams.ForTests));
    }

    [Fact]
    public void Create_rejects_identical_passwords_and_identical_logins()
    {
        using var dir = new TempDir();
        var samePassword = new MasterSetup("Bruno", "bruno", TestVault.Pw1);
        Assert.ThrowsAny<ArgumentException>(() =>
            ElectionVault.Create(dir.Dir, "Teste", TestVault.Master1, samePassword, KdfParams.ForTests));

        var sameLogin = new MasterSetup("Bruno", "ANA", TestVault.Pw2);
        Assert.ThrowsAny<ArgumentException>(() =>
            ElectionVault.Create(dir.Dir, "Teste", TestVault.Master1, sameLogin, KdfParams.ForTests));
    }

    [Fact]
    public void Failed_create_leaves_no_files_behind()
    {
        using var dir = new TempDir();
        var shortPassword = new MasterSetup("Ana", "ana", "curta");
        Assert.ThrowsAny<ArgumentException>(() =>
            ElectionVault.Create(dir.Dir, "Teste", shortPassword, TestVault.Master2, KdfParams.ForTests));

        Assert.False(File.Exists(Path.Combine(dir.Dir, ElectionVault.DbFileName)));
        Assert.False(File.Exists(Path.Combine(dir.Dir, ElectionVault.MetaFileName)));
    }

    [Fact]
    public void Voter_registration_enforces_unique_registration_number_ignoring_case()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        TestVault.Exec(vault,
            "INSERT INTO eleitor (matricula, origem, criado_em) VALUES ('2024ABC001', 'MANUAL', 'agora');");
        Assert.Throws<SqliteException>(() => TestVault.Exec(vault,
            "INSERT INTO eleitor (matricula, origem, criado_em) VALUES ('2024abc001', 'MANUAL', 'agora');"));
    }

    [Fact]
    public void Ballot_number_keeps_leading_zero()
    {
        using var dir = new TempDir();
        using ElectionVault vault = TestVault.Create(dir.Dir);

        TestVault.Exec(vault, "INSERT INTO chapa (numero, nome, criada_em) VALUES ('01', 'Chapa Um', 'agora');");
        Assert.Equal("01", TestVault.Scalar<string>(vault, "SELECT numero FROM chapa;"));
    }
}
