using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Urna.Core.Audit;

/// <summary>Um registro do log de auditoria.</summary>
public sealed record LogEntry(
    long Seq,
    string DataHora,
    string Usuario,
    string Acao,
    string Detalhes,
    byte[] HashAnterior,
    byte[] Hash);

/// <summary>Resultado da verificação de integridade do log.</summary>
public sealed record LogVerification(bool Ok, long Count, string HeadHash, long? FirstBadSeq, string? Reason)
{
    internal static LogVerification Success(long count, byte[] head) =>
        new(true, count, Convert.ToHexString(head), null, null);

    internal static LogVerification Fail(long count, long badSeq, string reason) =>
        new(false, count, string.Empty, badSeq, reason);
}

/// <summary>
/// Log de auditoria encadeado por hash: cada registro inclui o hash do anterior (SHA-256).
/// Editar ou apagar um registro do meio quebra a cadeia e <see cref="Verify"/> acusa.
/// Apagar apenas o ÚLTIMO registro não quebra a cadeia: por isso o <see cref="HeadHash"/> deve ser anotado em ata.
/// </summary>
public sealed class AuditLog
{
    private static readonly byte[] GenesisHash = new byte[32];

    private readonly SqliteConnection _connection;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();

    public AuditLog(SqliteConnection connection, Func<DateTimeOffset>? clock = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    internal static string FormatTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Acrescenta um registro (em transação própria). Nunca coloque senhas, chaves ou voto no texto.</summary>
    public LogEntry Append(string user, string action, string details = "")
    {
        ValidateArguments(user, action, details);

        lock (_gate)
        {
            using SqliteTransaction tx = _connection.BeginTransaction();
            LogEntry entry = AppendCore(tx, user, action, details);
            tx.Commit();
            return entry;
        }
    }

    /// <summary>
    /// Acrescenta um registro dentro de uma transação já aberta pelo chamador, para que a alteração de
    /// dados e o registro no log sejam gravados juntos (ou nenhum dos dois). O commit é do chamador.
    /// </summary>
    public LogEntry Append(SqliteTransaction transaction, string user, string action, string details = "")
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ValidateArguments(user, action, details);

        lock (_gate)
        {
            return AppendCore(transaction, user, action, details);
        }
    }

    private static void ValidateArguments(string user, string action, string details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(details);
    }

    private LogEntry AppendCore(SqliteTransaction tx, string user, string action, string details)
    {
        long seq = 1;
        byte[] previous = GenesisHash;
        using (SqliteCommand read = _connection.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT seq, hash FROM log_auditoria ORDER BY seq DESC LIMIT 1;";
            using SqliteDataReader reader = read.ExecuteReader();
            if (reader.Read())
            {
                seq = reader.GetInt64(0) + 1;
                previous = reader.GetFieldValue<byte[]>(1);
            }
        }

        string time = FormatTime(_clock());
        byte[] hash = ComputeHash(seq, time, user, action, details, previous);

        using (SqliteCommand insert = _connection.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText =
                "INSERT INTO log_auditoria (seq, data_hora, usuario, acao, detalhes, hash_anterior, hash) " +
                "VALUES ($seq, $time, $user, $action, $details, $previous, $hash);";
            insert.Parameters.AddWithValue("$seq", seq);
            insert.Parameters.AddWithValue("$time", time);
            insert.Parameters.AddWithValue("$user", user);
            insert.Parameters.AddWithValue("$action", action);
            insert.Parameters.AddWithValue("$details", details);
            insert.Parameters.AddWithValue("$previous", previous);
            insert.Parameters.AddWithValue("$hash", hash);
            insert.ExecuteNonQuery();
        }

        return new LogEntry(seq, time, user, action, details, previous, hash);
    }

    /// <summary>Lê todos os registros em ordem.</summary>
    public IReadOnlyList<LogEntry> Read()
    {
        var entries = new List<LogEntry>();
        using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText =
            "SELECT seq, data_hora, usuario, acao, detalhes, hash_anterior, hash FROM log_auditoria ORDER BY seq ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            entries.Add(new LogEntry(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetFieldValue<byte[]>(5), r.GetFieldValue<byte[]>(6)));
        }

        return entries;
    }

    /// <summary>Hash do último registro, em hexadecimal (todo zero se o log estiver vazio). Anotar na ata.</summary>
    public string HeadHash()
    {
        using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT hash FROM log_auditoria ORDER BY seq DESC LIMIT 1;";
        object? value = cmd.ExecuteScalar();
        return Convert.ToHexString(value is byte[] bytes ? bytes : GenesisHash);
    }

    /// <summary>Recalcula toda a cadeia e acusa o primeiro registro inconsistente.</summary>
    public LogVerification Verify()
    {
        long expectedSeq = 1;
        byte[] expectedPrevious = GenesisHash;

        using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText =
            "SELECT seq, data_hora, usuario, acao, detalhes, hash_anterior, hash FROM log_auditoria ORDER BY seq ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            long seq = r.GetInt64(0);
            string time = r.GetString(1);
            string user = r.GetString(2);
            string action = r.GetString(3);
            string details = r.GetString(4);
            byte[] previous = r.GetFieldValue<byte[]>(5);
            byte[] hash = r.GetFieldValue<byte[]>(6);
            long countSoFar = expectedSeq - 1;

            if (seq != expectedSeq)
                return LogVerification.Fail(countSoFar, expectedSeq,
                    "Sequência interrompida (registro removido ou inserido).");

            if (!previous.AsSpan().SequenceEqual(expectedPrevious))
                return LogVerification.Fail(countSoFar, seq, "Encadeamento quebrado.");

            byte[] recomputed = ComputeHash(seq, time, user, action, details, previous);
            if (!recomputed.AsSpan().SequenceEqual(hash))
                return LogVerification.Fail(countSoFar, seq, "Conteúdo do registro foi alterado.");

            expectedPrevious = hash;
            expectedSeq++;
        }

        return LogVerification.Success(expectedSeq - 1, expectedPrevious);
    }

    internal static byte[] ComputeHash(
        long seq, string time, string user, string action, string details, byte[] previous)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(seq);
            writer.Write(time);
            writer.Write(user);
            writer.Write(action);
            writer.Write(details);
            writer.Write(previous.Length);
            writer.Write(previous);
        }

        return SHA256.HashData(stream.ToArray());
    }
}
