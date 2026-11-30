using System.Globalization;
using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Security;
using Urna.Core.Storage;

namespace Urna.Core.Users;

/// <summary>Dados públicos de um usuário (nunca inclui o hash da senha).</summary>
public sealed record UserInfo(long Id, string Login, string Name, Role Role, bool Active, string CreatedAt);

/// <summary>
/// Login, cadastro e manutenção de usuários. Toda operação confere a sessão no banco
/// (usuário ativo, mesmo perfil) e a permissão, e registra o que importa no log de auditoria.
/// </summary>
public sealed class UserService
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);
    public const int MinOperatorPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    private readonly ElectionVault _vault;
    private readonly KdfParams _kdf;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Lazy<string> _dummyHash;
    private readonly object _gate;

    public UserService(ElectionVault vault, KdfParams? kdf = null, Func<DateTimeOffset>? clock = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _gate = vault.SyncRoot;
        _kdf = kdf ?? KdfParams.Default;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _dummyHash = new Lazy<string>(() => PasswordHasher.Hash("senha-fantasma-nao-usar", _kdf));
    }

    // ------------------------------------------------------------------------------------------
    // Login
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Entra no sistema. Lança <see cref="AuthenticationFailedException"/> (login ou senha incorretos, sem dizer qual)
    /// ou <see cref="AccountLockedException"/> (bloqueio temporário após 5 erros seguidos).
    /// </summary>
    public Session Login(string login, string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        lock (_gate)
        {
            DateTimeOffset now = _clock();
            UserRow? user = LoginRules.TryNormalize(login, out string normalized) ? FindByLogin(normalized) : null;

            if (user is null)
            {
                // Gasta o mesmo tempo de uma verificação real e NÃO grava o texto digitado
                // (alguém pode ter digitado a senha no campo de login).
                PasswordHasher.Verify(password, _dummyHash.Value);
                _vault.Log.Append("desconhecido", "LOGIN_FALHA", "Login não cadastrado.");
                throw new AuthenticationFailedException();
            }

            if (user.LockedUntil is { } until && until > now)
            {
                _vault.Log.Append(user.Login, "LOGIN_BLOQUEADO",
                    $"Tentativa durante o bloqueio (até {AuditLog.FormatTime(until)}).");
                throw new AccountLockedException(until);
            }

            bool passwordOk = PasswordHasher.Verify(password, user.Hash);

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();

            if (!passwordOk)
            {
                DateTimeOffset? lockedUntil = RecordFailure(tx, user, "LOGIN_FALHA", "Senha incorreta.", now);
                tx.Commit();
                if (lockedUntil is { } locked)
                    throw new AccountLockedException(locked);
                throw new AuthenticationFailedException();
            }

            if (!user.Active)
            {
                _vault.Log.Append(tx, user.Login, "LOGIN_FALHA", "Usuário desativado.");
                tx.Commit();
                throw new AuthenticationFailedException();
            }

            Exec(tx, "UPDATE usuario SET tentativas_falhas = 0, bloqueado_ate = NULL WHERE id = $id;",
                ("$id", user.Id));
            _vault.Log.Append(tx, user.Login, "LOGIN_OK", $"Perfil: {RoleMapping.ToDb(user.Role)}.");
            tx.Commit();

            return new Session(user.Id, user.Login, user.Name, user.Role);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Gerenciamento de usuários (somente master)
    // ------------------------------------------------------------------------------------------

    /// <summary>Cria um mesário ou auditor. Não é possível criar masters: só os dois da instalação existem.</summary>
    public UserInfo CreateUser(Session session, string name, string login, string password, Role role)
    {
        lock (_gate)
        {
            Authorize(session, Permission.ManageUsers);

            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            string normalized = LoginRules.Normalize(login);
            ValidatePassword(password);

            if (role == Role.Master)
                throw new InvalidOperationException(
                    "Só existem os dois masters criados na instalação; não é possível criar outro.");

            if (FindByLogin(normalized) is not null)
                throw new InvalidOperationException("Já existe um usuário com este login.");

            string hash = PasswordHasher.Hash(password, _kdf);
            string now = AuditLog.FormatTime(_clock());

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            Exec(tx,
                "INSERT INTO usuario (nome, login, senha_hash, perfil, ativo, criado_em) " +
                "VALUES ($name, $login, $hash, $role, 1, $time);",
                ("$name", name.Trim()), ("$login", normalized), ("$hash", hash),
                ("$role", RoleMapping.ToDb(role)), ("$time", now));
            _vault.Log.Append(tx, session.Login, "USUARIO_CRIADO",
                $"Login: {normalized}; perfil: {RoleMapping.ToDb(role)}.");
            tx.Commit();

            UserRow created = FindByLogin(normalized)!;
            return ToInfo(created);
        }
    }

    /// <summary>Lista todos os usuários (sem hashes).</summary>
    public IReadOnlyList<UserInfo> ListUsers(Session session)
    {
        lock (_gate)
        {
            Authorize(session, Permission.ManageUsers);

            var users = new List<UserInfo>();
            using SqliteCommand cmd = _vault.Connection.CreateCommand();
            cmd.CommandText = SelectColumns + " ORDER BY id ASC;";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                users.Add(ToInfo(ReadRow(r)));
            return users;
        }
    }

    /// <summary>Ativa ou desativa um usuário (nunca se apaga). Masters não podem ser desativados.</summary>
    public void SetActive(Session session, long userId, bool active)
    {
        lock (_gate)
        {
            Authorize(session, Permission.ManageUsers);

            UserRow target = FindById(userId) ?? throw new InvalidOperationException("Usuário não encontrado.");
            if (target.Role == Role.Master)
                throw new InvalidOperationException("Os masters não podem ser desativados.");

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            Exec(tx,
                "UPDATE usuario SET ativo = $active, tentativas_falhas = 0, bloqueado_ate = NULL WHERE id = $id;",
                ("$active", active ? 1 : 0), ("$id", userId));
            _vault.Log.Append(tx, session.Login, active ? "USUARIO_REATIVADO" : "USUARIO_DESATIVADO",
                $"Login: {target.Login}.");
            tx.Commit();
        }
    }

    /// <summary>
    /// Define uma nova senha para mesário ou auditor (esqueceu a senha) e remove qualquer bloqueio.
    /// A senha dos masters não muda aqui: ela é parte da chave do banco (ver Fase 7).
    /// </summary>
    public void ResetPassword(Session session, long userId, string newPassword)
    {
        lock (_gate)
        {
            Authorize(session, Permission.ManageUsers);
            ValidatePassword(newPassword);

            UserRow target = FindById(userId) ?? throw new InvalidOperationException("Usuário não encontrado.");
            if (target.Role == Role.Master)
                throw new InvalidOperationException(
                    "A senha dos masters faz parte da chave do banco e não pode ser trocada por aqui.");

            string hash = PasswordHasher.Hash(newPassword, _kdf);

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            Exec(tx,
                "UPDATE usuario SET senha_hash = $hash, tentativas_falhas = 0, bloqueado_ate = NULL WHERE id = $id;",
                ("$hash", hash), ("$id", userId));
            _vault.Log.Append(tx, session.Login, "SENHA_REDEFINIDA", $"Login: {target.Login}.");
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------------------------------
    // Qualquer usuário logado
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// O próprio usuário troca a sua senha (mesário/auditor). Senha atual errada conta como tentativa falha.
    /// </summary>
    public void ChangeOwnPassword(Session session, string currentPassword, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);

        lock (_gate)
        {
            UserRow user = RequireActiveSession(session);
            ValidatePassword(newPassword);

            if (user.Role == Role.Master)
                throw new InvalidOperationException(
                    "A senha dos masters faz parte da chave do banco e não pode ser trocada por aqui.");

            DateTimeOffset now = _clock();
            if (user.LockedUntil is { } until && until > now)
            {
                _vault.Log.Append(user.Login, "LOGIN_BLOQUEADO", "Troca de senha durante o bloqueio.");
                throw new AccountLockedException(until);
            }

            if (!PasswordHasher.Verify(currentPassword, user.Hash))
            {
                using SqliteTransaction failTx = _vault.Connection.BeginTransaction();
                DateTimeOffset? lockedUntil =
                    RecordFailure(failTx, user, "SENHA_TROCA_FALHA", "Senha atual incorreta.", now);
                failTx.Commit();
                if (lockedUntil is { } locked)
                    throw new AccountLockedException(locked);
                throw new AuthenticationFailedException();
            }

            string hash = PasswordHasher.Hash(newPassword, _kdf);

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            Exec(tx,
                "UPDATE usuario SET senha_hash = $hash, tentativas_falhas = 0, bloqueado_ate = NULL WHERE id = $id;",
                ("$hash", hash), ("$id", user.Id));
            _vault.Log.Append(tx, user.Login, "SENHA_ALTERADA", "O próprio usuário trocou a senha.");
            tx.Commit();
        }
    }

    /// <summary>
    /// Confirmação dos DOIS masters (abrir/encerrar a votação): cada um digita a sua senha, em qualquer ordem.
    /// Exige as duas contas de master, ativas e diferentes. Devolve quem digitou a senha A e quem digitou a B.
    /// Erros somam no bloqueio de cada master que não foi reconhecido (5 erros = 5 minutos) e não revelam qual senha falhou.
    /// </summary>
    public (UserInfo FirstPassword, UserInfo SecondPassword) VerifyMasterPair(string passwordA, string passwordB)
    {
        ArgumentNullException.ThrowIfNull(passwordA);
        ArgumentNullException.ThrowIfNull(passwordB);

        lock (_gate)
        {
            DateTimeOffset now = _clock();
            var masters = new List<UserRow>();
            using (SqliteCommand cmd = _vault.Connection.CreateCommand())
            {
                cmd.CommandText = SelectColumns + " WHERE perfil = 'MASTER' AND ativo = 1 ORDER BY id;";
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                    masters.Add(ReadRow(r));
            }

            if (masters.Count != 2)
                throw new InvalidOperationException("Os dois masters precisam estar ativos para esta confirmação.");

            foreach (UserRow master in masters)
            {
                if (master.LockedUntil is { } until && until > now)
                {
                    _vault.Log.Append(master.Login, "LOGIN_BLOQUEADO",
                        $"Tentativa de confirmação durante o bloqueio (até {AuditLog.FormatTime(until)}).");
                    throw new AccountLockedException(until);
                }
            }

            UserRow m1 = masters[0];
            UserRow m2 = masters[1];
            bool a1 = PasswordHasher.Verify(passwordA, m1.Hash);
            bool a2 = PasswordHasher.Verify(passwordA, m2.Hash);
            bool b1 = PasswordHasher.Verify(passwordB, m1.Hash);
            bool b2 = PasswordHasher.Verify(passwordB, m2.Hash);

            if (a1 && b2)
                return (ToInfo(m1), ToInfo(m2));
            if (a2 && b1)
                return (ToInfo(m2), ToInfo(m1));

            DateTimeOffset? lockedUntil = null;
            using (SqliteTransaction tx = _vault.Connection.BeginTransaction())
            {
                if (!(a1 || b1))
                    lockedUntil = RecordFailure(tx, m1, "CONFIRMACAO_FALHA", "Senha incorreta na confirmação dos dois masters.", now);
                if (!(a2 || b2))
                {
                    DateTimeOffset? other = RecordFailure(tx, m2, "CONFIRMACAO_FALHA", "Senha incorreta na confirmação dos dois masters.", now);
                    lockedUntil ??= other;
                }

                tx.Commit();
            }

            if (lockedUntil is { } locked)
                throw new AccountLockedException(locked);
            throw new AuthenticationFailedException();
        }
    }

    /// <summary>
    /// Confere se a sessão ainda vale (usuário ativo, mesmo perfil) e se tem a permissão.
    /// Serviços das próximas etapas chamam isto antes de agir. Registra ACESSO_NEGADO quando falha.
    /// </summary>
    public void Authorize(Session session, Permission permission)
    {
        ArgumentNullException.ThrowIfNull(session);

        UserRow? current = FindById(session.UserId);
        if (current is null || !current.Active || current.Role != session.Role ||
            !Permissions.Can(current.Role, permission))
        {
            _vault.Log.Append(session.Login, "ACESSO_NEGADO", $"Permissão necessária: {permission}.");
            throw new AccessDeniedException();
        }
    }

    internal bool CanAny(Session session, params Permission[] permissions)
    {
        ArgumentNullException.ThrowIfNull(session);
        UserRow? current = FindById(session.UserId);
        return current is not null && current.Active && current.Role == session.Role &&
               permissions.Any(p => Permissions.Can(current.Role, p));
    }

    // ------------------------------------------------------------------------------------------
    // Internos
    // ------------------------------------------------------------------------------------------

    private sealed record UserRow(
        long Id, string Name, string Login, string Hash, Role Role, bool Active,
        int Failures, DateTimeOffset? LockedUntil, string CreatedAt);

    private const string SelectColumns =
        "SELECT id, nome, login, senha_hash, perfil, ativo, tentativas_falhas, bloqueado_ate, criado_em FROM usuario";

    private static UserInfo ToInfo(UserRow row) =>
        new(row.Id, row.Login, row.Name, row.Role, row.Active, row.CreatedAt);

    private static UserRow ReadRow(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        RoleMapping.FromDb(r.GetString(4)),
        r.GetInt64(5) == 1,
        (int)r.GetInt64(6),
        r.IsDBNull(7) ? null : DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        r.GetString(8));

    private UserRow? FindByLogin(string normalizedLogin)
    {
        using SqliteCommand cmd = _vault.Connection.CreateCommand();
        cmd.CommandText = SelectColumns + " WHERE login = $login;";
        cmd.Parameters.AddWithValue("$login", normalizedLogin);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    private UserRow? FindById(long id)
    {
        using SqliteCommand cmd = _vault.Connection.CreateCommand();
        cmd.CommandText = SelectColumns + " WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    /// <summary>Sessão válida (usuário ainda ativo e com o mesmo perfil), sem exigir permissão específica.</summary>
    private UserRow RequireActiveSession(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);

        UserRow? current = FindById(session.UserId);
        if (current is null || !current.Active || current.Role != session.Role)
        {
            _vault.Log.Append(session.Login, "ACESSO_NEGADO", "Sessão não é mais válida.");
            throw new AccessDeniedException();
        }

        return current;
    }

    /// <summary>
    /// Soma uma tentativa falha dentro da transação. Ao chegar em 5, bloqueia por 5 minutos
    /// (e zera o contador). Retorna o fim do bloqueio, se houve.
    /// </summary>
    private DateTimeOffset? RecordFailure(
        SqliteTransaction tx, UserRow user, string action, string detail, DateTimeOffset now)
    {
        int failures = user.Failures + 1;
        DateTimeOffset? lockedUntil = null;
        if (failures >= MaxFailedAttempts)
        {
            lockedUntil = now + LockDuration;
            failures = 0;
        }

        Exec(tx, "UPDATE usuario SET tentativas_falhas = $failures, bloqueado_ate = $until WHERE id = $id;",
            ("$failures", failures),
            ("$until", lockedUntil is { } l ? AuditLog.FormatTime(l) : null),
            ("$id", user.Id));

        _vault.Log.Append(tx, user.Login, action, detail);
        if (lockedUntil is { } until)
        {
            _vault.Log.Append(tx, user.Login, "LOGIN_BLOQUEADO",
                $"Bloqueado após {MaxFailedAttempts} tentativas, até {AuditLog.FormatTime(until)}.");
        }

        return lockedUntil;
    }

    private static void ValidatePassword(string? password)
    {
        if (password is null || password.Length < MinOperatorPasswordLength)
            throw new ArgumentException($"A senha precisa ter pelo menos {MinOperatorPasswordLength} caracteres.");
        if (password.Length > MaxPasswordLength)
            throw new ArgumentException($"A senha pode ter no máximo {MaxPasswordLength} caracteres.");
    }

    private void Exec(SqliteTransaction tx, string sql, params (string Name, object? Value)[] args)
    {
        using SqliteCommand cmd = _vault.Connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach ((string name, object? value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
