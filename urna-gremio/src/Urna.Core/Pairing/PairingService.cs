using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Elections;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Pairing;

/// <summary>
/// Guarda a chave de pareamento da urna (dentro do banco criptografado). Só master. A chave nunca vai para o log.
/// Refazer a chave só é possível na preparação (depois disso a urna já estaria pareada e lacrada).
/// </summary>
public sealed class PairingService
{
    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public PairingService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    private object Gate => _vault.SyncRoot;

    private SqliteConnection Db => _vault.Connection;

    /// <summary>Devolve a chave de pareamento; cria uma na primeira vez.</summary>
    public byte[] GetOrCreateKey(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);

            byte[]? existing = Read();
            if (existing is not null)
                return existing;

            return Store(session, PairingKey.Generate(), "PAREAMENTO_CRIADO", "Chave de pareamento da urna criada.");
        }
    }

    /// <summary>Troca a chave (a urna precisa ser pareada de novo). Só na preparação.</summary>
    public byte[] Regenerate(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);
            ElectionStateMapping.RequirePreparation(Db);

            return Store(session, PairingKey.Generate(), "PAREAMENTO_REGERADO",
                "Chave de pareamento da urna refeita; a urna precisa ser pareada de novo.");
        }
    }

    private byte[]? Read()
    {
        object? value = SqlHelper.Scalar(Db, null, "SELECT chave FROM urna_pareamento WHERE id = 1;");
        return value as byte[];
    }

    private byte[] Store(Session session, byte[] key, string action, string details)
    {
        using SqliteTransaction tx = Db.BeginTransaction();
        SqlHelper.Exec(Db, tx,
            "INSERT INTO urna_pareamento (id, chave, criada_em) VALUES (1, $key, $time) " +
            "ON CONFLICT(id) DO UPDATE SET chave = excluded.chave, criada_em = excluded.criada_em;",
            ("$key", key), ("$time", AuditLog.FormatTime(DateTimeOffset.UtcNow)));
        _vault.Log.Append(tx, session.Login, action, details);
        tx.Commit();
        return key;
    }
}
