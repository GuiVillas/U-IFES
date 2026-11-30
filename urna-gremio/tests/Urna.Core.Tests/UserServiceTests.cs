using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Tests;

public class UserServiceTests
{
    private const string MesarioPassword = "mesa-senha-1";

    /// <summary>Eleição pronta, com relógio falso e o master "ana" já logado.</summary>
    private sealed class Env : IDisposable
    {
        private readonly TempDir _dir = new();

        public Env()
        {
            Vault = TestVault.Create(_dir.Dir, Clock.Get);
            Users = new UserService(Vault, KdfParams.ForTests, Clock.Get);
            Ana = Users.Login("ana", TestVault.Pw1);
        }

        public FakeClock Clock { get; } = new();
        public ElectionVault Vault { get; }
        public UserService Users { get; }
        public Session Ana { get; }

        public UserInfo CreateMesario(string login = "mesa1") =>
            Users.CreateUser(Ana, "Mesário Um", login, MesarioPassword, Role.Mesario);

        public UserInfo CreateAuditor(string login = "audit1") =>
            Users.CreateUser(Ana, "Auditor Um", login, MesarioPassword, Role.Auditor);

        public long LogCount(string action) =>
            Vault.Log.Read().LongCount(e => e.Acao == action);

        public void Dispose()
        {
            Vault.Dispose();
            _dir.Dispose();
        }
    }

    // ------------------------------------------------------------------ login

    [Fact]
    public void Master_can_log_in_with_the_installation_password()
    {
        using var env = new Env();
        Assert.Equal(Role.Master, env.Ana.Role);
        Assert.Equal("ana", env.Ana.Login);
        Assert.Equal(1, env.LogCount("LOGIN_OK"));
    }

    [Fact]
    public void Login_ignores_case_and_surrounding_spaces()
    {
        using var env = new Env();
        Session session = env.Users.Login("  ANA ", TestVault.Pw1);
        Assert.Equal("ana", session.Login);
    }

    [Fact]
    public void Wrong_password_and_unknown_login_give_the_same_error()
    {
        using var env = new Env();

        var wrongPassword = Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ana", "errada-123456"));
        var unknownLogin = Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ninguem", "errada-123456"));

        Assert.Equal(wrongPassword.Message, unknownLogin.Message);
    }

    [Fact]
    public void Failed_logins_are_logged_without_the_typed_text()
    {
        using var env = new Env();
        const string typedAsLogin = "minha-senha-secreta-99";

        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login(typedAsLogin, "x"));
        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ana", "senha-errada-secreta"));

        foreach (var entry in env.Vault.Log.Read())
        {
            Assert.DoesNotContain(typedAsLogin, entry.Detalhes + entry.Usuario);
            Assert.DoesNotContain("senha-errada-secreta", entry.Detalhes);
            Assert.DoesNotContain(TestVault.Pw1, entry.Detalhes);
        }

        Assert.Equal(2, env.LogCount("LOGIN_FALHA"));
    }

    [Fact]
    public void Five_wrong_passwords_lock_the_account_for_five_minutes()
    {
        using var env = new Env();

        for (int i = 0; i < 4; i++)
            Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ana", "errada-123456"));

        var locked = Assert.Throws<AccountLockedException>(() => env.Users.Login("ana", "errada-123456"));
        Assert.Equal(env.Clock.Now + UserService.LockDuration, locked.LockedUntil);

        // Durante o bloqueio, nem a senha certa entra.
        env.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Throws<AccountLockedException>(() => env.Users.Login("ana", TestVault.Pw1));

        // Depois do prazo, volta ao normal.
        env.Clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Session session = env.Users.Login("ana", TestVault.Pw1);
        Assert.Equal("ana", session.Login);
        Assert.True(env.LogCount("LOGIN_BLOQUEADO") >= 2);
    }

    [Fact]
    public void Successful_login_resets_the_failure_counter()
    {
        using var env = new Env();

        for (int i = 0; i < 4; i++)
            Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ana", "errada-123456"));

        env.Users.Login("ana", TestVault.Pw1);

        for (int i = 0; i < 4; i++)
            Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("ana", "errada-123456"));

        // Ainda não bloqueou: 4 erros depois do login bem-sucedido.
        Assert.Equal("ana", env.Users.Login("ana", TestVault.Pw1).Login);
    }

    [Fact]
    public void Lock_only_affects_the_account_that_failed()
    {
        using var env = new Env();
        env.CreateMesario();

        for (int i = 0; i < 5; i++)
        {
            try
            {
                env.Users.Login("mesa1", "errada-123456");
            }
            catch (AuthenticationFailedException)
            {
            }
        }

        Assert.Throws<AccountLockedException>(() => env.Users.Login("mesa1", MesarioPassword));
        Assert.Equal("ana", env.Users.Login("ana", TestVault.Pw1).Login);
    }

    // ------------------------------------------------------------------ cadastro

    [Fact]
    public void Master_creates_a_mesario_who_can_log_in()
    {
        using var env = new Env();
        UserInfo created = env.CreateMesario("Mesa.Um");

        Assert.Equal("mesa.um", created.Login);
        Assert.Equal(Role.Mesario, created.Role);
        Assert.True(created.Active);

        Session session = env.Users.Login("MESA.UM", MesarioPassword);
        Assert.Equal(Role.Mesario, session.Role);
        Assert.Equal(1, env.LogCount("USUARIO_CRIADO"));
    }

    [Fact]
    public void Operator_password_is_stored_only_as_a_hash()
    {
        using var env = new Env();
        env.CreateMesario();

        string stored = TestVault.Scalar<string>(env.Vault, "SELECT senha_hash FROM usuario WHERE login = 'mesa1';");
        Assert.StartsWith("argon2id$", stored);
        Assert.DoesNotContain(MesarioPassword, stored);

        foreach (var entry in env.Vault.Log.Read())
            Assert.DoesNotContain(MesarioPassword, entry.Detalhes);
    }

    [Fact]
    public void Mesario_and_auditor_cannot_manage_users()
    {
        using var env = new Env();
        env.CreateMesario();
        env.CreateAuditor();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);
        Session auditor = env.Users.Login("audit1", MesarioPassword);

        Assert.Throws<AccessDeniedException>(() =>
            env.Users.CreateUser(mesario, "Outro", "outro1", MesarioPassword, Role.Mesario));
        Assert.Throws<AccessDeniedException>(() => env.Users.ListUsers(mesario));
        Assert.Throws<AccessDeniedException>(() => env.Users.ListUsers(auditor));
        Assert.Throws<AccessDeniedException>(() => env.Users.SetActive(mesario, 1, false));
        Assert.Throws<AccessDeniedException>(() => env.Users.ResetPassword(auditor, 3, "nova-senha-123"));

        Assert.Equal(5, env.LogCount("ACESSO_NEGADO"));
    }

    [Fact]
    public void Authorize_follows_the_permission_matrix()
    {
        using var env = new Env();
        env.CreateMesario();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);

        env.Users.Authorize(mesario, Permission.AuthorizeVoter);
        Assert.Throws<AccessDeniedException>(() => env.Users.Authorize(mesario, Permission.ViewLog));
        env.Users.Authorize(env.Ana, Permission.OpenCloseElection);
    }

    [Fact]
    public void Cannot_create_another_master()
    {
        using var env = new Env();
        Assert.Throws<InvalidOperationException>(() =>
            env.Users.CreateUser(env.Ana, "Terceiro", "terceiro", MesarioPassword, Role.Master));
    }

    [Fact]
    public void Duplicate_login_is_rejected_ignoring_case()
    {
        using var env = new Env();
        env.CreateMesario("mesa1");

        Assert.Throws<InvalidOperationException>(() => env.CreateMesario("MESA1"));
        Assert.Throws<InvalidOperationException>(() => env.CreateMesario("Ana"));
    }

    [Fact]
    public void Invalid_login_or_short_password_is_rejected()
    {
        using var env = new Env();

        Assert.ThrowsAny<ArgumentException>(() =>
            env.Users.CreateUser(env.Ana, "X", "a b", MesarioPassword, Role.Mesario));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Users.CreateUser(env.Ana, "X", "valido1", "curta", Role.Mesario));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Users.CreateUser(env.Ana, " ", "valido1", MesarioPassword, Role.Mesario));
        Assert.DoesNotContain(env.Users.ListUsers(env.Ana), u => u.Login == "valido1");
    }

    [Fact]
    public void ListUsers_shows_masters_and_created_users()
    {
        using var env = new Env();
        env.CreateMesario();

        var users = env.Users.ListUsers(env.Ana);
        Assert.Equal(3, users.Count);
        Assert.Equal(2, users.Count(u => u.Role == Role.Master));
        Assert.Contains(users, u => u.Login == "mesa1" && u.Role == Role.Mesario);
    }

    // ------------------------------------------------------------------ ativar / desativar

    [Fact]
    public void Deactivated_user_cannot_log_in_and_existing_session_stops_working()
    {
        using var env = new Env();
        UserInfo mesarioInfo = env.CreateMesario();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);

        env.Users.SetActive(env.Ana, mesarioInfo.Id, false);

        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("mesa1", MesarioPassword));
        Assert.Throws<AccessDeniedException>(() => env.Users.Authorize(mesario, Permission.AuthorizeVoter));
        Assert.Equal(1, env.LogCount("USUARIO_DESATIVADO"));
    }

    [Fact]
    public void Reactivated_user_can_log_in_again()
    {
        using var env = new Env();
        UserInfo mesarioInfo = env.CreateMesario();

        env.Users.SetActive(env.Ana, mesarioInfo.Id, false);
        env.Users.SetActive(env.Ana, mesarioInfo.Id, true);

        Assert.Equal("mesa1", env.Users.Login("mesa1", MesarioPassword).Login);
        Assert.Equal(1, env.LogCount("USUARIO_REATIVADO"));
    }

    [Fact]
    public void Masters_cannot_be_deactivated()
    {
        using var env = new Env();
        long bruno = env.Users.ListUsers(env.Ana).Single(u => u.Login == "bruno").Id;

        Assert.Throws<InvalidOperationException>(() => env.Users.SetActive(env.Ana, bruno, false));
        Assert.Throws<InvalidOperationException>(() => env.Users.SetActive(env.Ana, env.Ana.UserId, false));
    }

    [Fact]
    public void SetActive_on_unknown_user_throws()
    {
        using var env = new Env();
        Assert.Throws<InvalidOperationException>(() => env.Users.SetActive(env.Ana, 9999, false));
    }

    // ------------------------------------------------------------------ senhas

    [Fact]
    public void Master_resets_a_mesario_password_and_clears_the_lock()
    {
        using var env = new Env();
        UserInfo mesarioInfo = env.CreateMesario();

        for (int i = 0; i < 5; i++)
        {
            try
            {
                env.Users.Login("mesa1", "errada-123456");
            }
            catch (AuthenticationFailedException)
            {
            }
        }

        env.Users.ResetPassword(env.Ana, mesarioInfo.Id, "senha-nova-456");

        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("mesa1", MesarioPassword));
        Assert.Equal("mesa1", env.Users.Login("mesa1", "senha-nova-456").Login);
        Assert.Equal(1, env.LogCount("SENHA_REDEFINIDA"));
    }

    [Fact]
    public void Master_password_cannot_be_reset_or_changed_here()
    {
        using var env = new Env();

        Assert.Throws<InvalidOperationException>(() => env.Users.ResetPassword(env.Ana, env.Ana.UserId, "senha-nova-456"));
        Assert.Throws<InvalidOperationException>(() =>
            env.Users.ChangeOwnPassword(env.Ana, TestVault.Pw1, "senha-nova-456"));

        // A senha antiga continua valendo, e ainda abre o banco.
        Assert.Equal("ana", env.Users.Login("ana", TestVault.Pw1).Login);
    }

    [Fact]
    public void User_changes_own_password()
    {
        using var env = new Env();
        env.CreateMesario();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);

        env.Users.ChangeOwnPassword(mesario, MesarioPassword, "senha-nova-456");

        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("mesa1", MesarioPassword));
        Assert.Equal("mesa1", env.Users.Login("mesa1", "senha-nova-456").Login);
        Assert.Equal(1, env.LogCount("SENHA_ALTERADA"));
    }

    [Fact]
    public void Changing_password_with_wrong_current_password_fails_and_counts_as_a_failure()
    {
        using var env = new Env();
        env.CreateMesario();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);

        for (int i = 0; i < 4; i++)
        {
            Assert.Throws<AuthenticationFailedException>(() =>
                env.Users.ChangeOwnPassword(mesario, "errada-123456", "senha-nova-456"));
        }

        Assert.Throws<AccountLockedException>(() =>
            env.Users.ChangeOwnPassword(mesario, "errada-123456", "senha-nova-456"));

        // A senha antiga continua a mesma (e bloqueada por ora).
        Assert.Throws<AccountLockedException>(() => env.Users.Login("mesa1", MesarioPassword));
    }

    [Fact]
    public void New_password_must_meet_the_minimum_length()
    {
        using var env = new Env();
        env.CreateMesario();
        Session mesario = env.Users.Login("mesa1", MesarioPassword);

        Assert.ThrowsAny<ArgumentException>(() => env.Users.ChangeOwnPassword(mesario, MesarioPassword, "curta"));
        Assert.Equal("mesa1", env.Users.Login("mesa1", MesarioPassword).Login);
    }

    // ------------------------------------------------------------------ log

    [Fact]
    public void Audit_chain_stays_valid_after_all_these_operations()
    {
        using var env = new Env();
        UserInfo mesarioInfo = env.CreateMesario();
        env.CreateAuditor();
        Assert.Throws<AuthenticationFailedException>(() => env.Users.Login("mesa1", "errada-123456"));
        env.Users.SetActive(env.Ana, mesarioInfo.Id, false);
        env.Users.SetActive(env.Ana, mesarioInfo.Id, true);
        env.Users.ResetPassword(env.Ana, mesarioInfo.Id, "senha-nova-456");

        var result = env.Vault.Log.Verify();
        Assert.True(result.Ok);
        Assert.True(result.Count >= 8);
    }

    [Fact]
    public void Master_login_is_stored_normalized_at_installation()
    {
        using var dir = new TempDir();
        var upperCase = new MasterSetup("Ana Souza", "ANA", TestVault.Pw1);
        using ElectionVault vault = ElectionVault.Create(dir.Dir, "Teste", upperCase, TestVault.Master2, KdfParams.ForTests);

        Assert.Equal("ana", TestVault.Scalar<string>(vault, "SELECT login FROM usuario WHERE id = 1;"));
    }
}
