using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Security;

namespace Urna.Core.Storage;

/// <summary>Dados para criar um dos dois masters na instalação.</summary>
public sealed record MasterSetup(string Name, string Login, string Password);

/// <summary>
/// O "cofre" da eleição: banco SQLCipher cuja chave só existe com as senhas dos DOIS masters.
/// </summary>
public sealed class ElectionVault : IDisposable
{
    public const string DbFileName = "eleicao.db";
    public const string MetaFileName = "eleicao.meta";
    public const int MinPasswordLength = 10;

    private ElectionVault(SqliteConnection connection, AuditLog log)
    {
        Connection = connection;
        Log = log;
    }

    /// <summary>Conexão já aberta e já com a chave aplicada.</summary>
    public SqliteConnection Connection { get; }

    /// <summary>
    /// Trava compartilhada: todos os serviços serializam o acesso à conexão por aqui
    /// (uma conexão SQLite não pode ter duas transações ao mesmo tempo).
    /// </summary>
    internal object SyncRoot { get; } = new();

    public AuditLog Log { get; }

    /// <summary>Instalação: cria banco, metadados, os dois masters e o primeiro registro do log.</summary>
    public static ElectionVault Create(
        string directory,
        string electionName,
        MasterSetup master1,
        MasterSetup master2,
        KdfParams? kdf = null,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(electionName);
        ValidateMaster(master1, "Master 1");
        ValidateMaster(master2, "Master 2");

        // Logins são guardados normalizados (minúsculas, formato validado), como os demais usuários.
        master1 = master1 with { Login = LoginRules.Normalize(master1.Login) };
        master2 = master2 with { Login = LoginRules.Normalize(master2.Login) };

        if (string.Equals(master1.Login.Trim(), master2.Login.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Os dois masters precisam ter logins diferentes.");
        if (master1.Password == master2.Password)
            throw new ArgumentException("Os dois masters precisam ter senhas diferentes.");

        kdf ??= KdfParams.Default;
        kdf.Validate();
        clock ??= () => DateTimeOffset.UtcNow;

        Directory.CreateDirectory(directory);
        string dbPath = Path.Combine(directory, DbFileName);
        string metaPath = Path.Combine(directory, MetaFileName);
        if (File.Exists(dbPath) || File.Exists(metaPath))
            throw new InvalidOperationException("Já existe uma eleição nesta pasta.");

        VaultMeta meta = VaultMeta.CreateNew(kdf);
        byte[] key = KeyDerivation.DeriveDatabaseKey(
            master1.Password, meta.Salt1, master2.Password, meta.Salt2, meta.DbSalt, kdf);

        SqliteConnection? connection = null;
        try
        {
            connection = OpenKeyed(dbPath, key, mustExist: false);
            Schema.Apply(connection);

            string hash1 = PasswordHasher.Hash(master1.Password, kdf);
            string hash2 = PasswordHasher.Hash(master2.Password, kdf);
            string now = AuditLog.FormatTime(clock());

            using (SqliteTransaction tx = connection.BeginTransaction())
            {
                Execute(connection, tx,
                    "INSERT INTO eleicao (id, nome, criada_em) VALUES (1, $name, $time);",
                    ("$name", electionName.Trim()), ("$time", now));
                InsertMaster(connection, tx, master1, hash1, now);
                InsertMaster(connection, tx, master2, hash2, now);
                tx.Commit();
            }

            var log = new AuditLog(connection, clock);
            log.Append("sistema", "INSTALACAO",
                $"Eleição criada. Masters: {master1.Login.Trim()}, {master2.Login.Trim()}.");

            meta.Save(metaPath);
            return new ElectionVault(connection, log);
        }
        catch
        {
            connection?.Dispose();
            TryDelete(dbPath);
            TryDelete(dbPath + "-journal");
            TryDelete(metaPath);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Desbloqueio: precisa da senha do Master 1 e da senha do Master 2, nessa ordem.
    /// Lança <see cref="InvalidCredentialsException"/> se qualquer uma estiver errada.
    /// </summary>
    public static ElectionVault Open(
        string directory,
        string password1,
        string password2,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(password1);
        ArgumentNullException.ThrowIfNull(password2);

        string dbPath = Path.Combine(directory, DbFileName);
        string metaPath = Path.Combine(directory, MetaFileName);
        if (!File.Exists(dbPath))
            throw new FileNotFoundException("Banco da eleição não encontrado.", dbPath);
        if (!File.Exists(metaPath))
            throw new FileNotFoundException("Arquivo de metadados da eleição não encontrado.", metaPath);

        VaultMeta meta = VaultMeta.Load(metaPath);
        byte[] key = KeyDerivation.DeriveDatabaseKey(
            password1, meta.Salt1, password2, meta.Salt2, meta.DbSalt, meta.ToKdfParams());
        try
        {
            SqliteConnection connection = OpenKeyed(dbPath, key, mustExist: true);
            try
            {
                var log = new AuditLog(connection, clock);
                log.Append("sistema", "DESBLOQUEIO", "Banco aberto com as senhas dos dois masters.");
                return new ElectionVault(connection, log);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Desbloqueio para a interface: os dois masters digitam as senhas em qualquer ordem.
    /// Tenta (A, B) e, se falhar, (B, A). Continua exigindo as DUAS senhas certas.
    /// </summary>
    public static ElectionVault OpenAnyOrder(
        string directory,
        string passwordA,
        string passwordB,
        Func<DateTimeOffset>? clock = null)
    {
        try
        {
            return Open(directory, passwordA, passwordB, clock);
        }
        catch (InvalidCredentialsException)
        {
            return Open(directory, passwordB, passwordA, clock);
        }
    }

    public void Dispose() => Connection.Dispose();

    // ---------------------------------------------------------------------------------------------

    private static SqliteConnection OpenKeyed(string dbPath, byte[] key, bool mustExist)
    {
        SqliteBootstrap.EnsureInitialized();

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = mustExist ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate,
            Pooling = false, // não segurar o arquivo aberto depois do Dispose
        };

        var connection = new SqliteConnection(builder.ToString());
        try
        {
            connection.Open();

            // Falhar fechado: sem SQLCipher, "PRAGMA key" não faz nada e o banco ficaria SEM criptografia.
            EnsureSqlCipher(connection);

            // Chave bruta de 256 bits (hexadecimal): o SQLCipher não aplica outro KDF por cima.
            Execute(connection, null, $"PRAGMA key = \"x'{Convert.ToHexString(key)}'\";");

            // Chave errada: a primeira leitura falha ("file is not a database").
            try
            {
                using SqliteCommand check = connection.CreateCommand();
                check.CommandText = "SELECT count(*) FROM sqlite_master;";
                check.ExecuteScalar();
            }
            catch (SqliteException)
            {
                throw new InvalidCredentialsException();
            }

            Execute(connection, null, "PRAGMA foreign_keys = ON;");
            Execute(connection, null, "PRAGMA secure_delete = ON;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void EnsureSqlCipher(SqliteConnection connection)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA cipher_version;";
        if (cmd.ExecuteScalar() is not string version || string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidOperationException(
                "SQLCipher não está disponível: o banco não seria criptografado. Operação abortada.");
        }
    }

    private static void ValidateMaster(MasterSetup master, string label)
    {
        ArgumentNullException.ThrowIfNull(master);
        if (string.IsNullOrWhiteSpace(master.Name))
            throw new ArgumentException($"{label}: o nome é obrigatório.");
        if (string.IsNullOrWhiteSpace(master.Login))
            throw new ArgumentException($"{label}: o login é obrigatório.");
        if (master.Password is null || master.Password.Length < MinPasswordLength)
            throw new ArgumentException($"{label}: a senha precisa ter pelo menos {MinPasswordLength} caracteres.");
    }

    private static void InsertMaster(
        SqliteConnection connection, SqliteTransaction tx, MasterSetup master, string passwordHash, string time)
    {
        Execute(connection, tx,
            "INSERT INTO usuario (nome, login, senha_hash, perfil, ativo, criado_em) " +
            "VALUES ($name, $login, $hash, 'MASTER', 1, $time);",
            ("$name", master.Name.Trim()), ("$login", master.Login.Trim()),
            ("$hash", passwordHash), ("$time", time));
    }

    private static void Execute(
        SqliteConnection connection, SqliteTransaction? tx, string sql,
        params (string Name, object? Value)[] args)
    {
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach ((string name, object? value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
