using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Elections;

/// <summary>Resultado da abertura/encerramento: quem confirmou e o hash do log para anotar na ata.</summary>
public sealed record CeremonyResult(string HeadHash, string FirstMaster, string SecondMaster);

/// <summary>
/// Abrir e encerrar a votação. Exige a confirmação dos DOIS masters (cada um digita a sua senha) e que quem
/// está logado tenha a permissão. O hash da cabeça do log vai para o registro e deve ser anotado na ata.
/// </summary>
public sealed class ElectionLifecycleService
{
    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public ElectionLifecycleService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    private object Gate => _vault.SyncRoot;

    /// <summary>PREPARAÇÃO → ABERTA. Exige ao menos uma chapa e um eleitor apto. Depois disso os cadastros travam.</summary>
    public CeremonyResult Open(Session session, string passwordA, string passwordB)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.OpenCloseElection);

            if (ElectionStateMapping.Read(_vault.Connection) != ElectionState.Preparation)
                throw new InvalidOperationException("A votação já foi aberta.");

            long slates = SqlHelper.ScalarLong(_vault.Connection, null, "SELECT count(*) FROM chapa;");
            long eligible = SqlHelper.ScalarLong(_vault.Connection, null,
                "SELECT count(*) FROM eleitor WHERE status = 'APTO';");
            if (slates == 0)
                throw new InvalidOperationException("Cadastre ao menos uma chapa antes de abrir a votação.");
            if (eligible == 0)
                throw new InvalidOperationException("Cadastre ao menos um eleitor apto antes de abrir a votação.");

            if (SqlHelper.ScalarLong(_vault.Connection, null, "SELECT count(*) FROM chave_eleicao;") == 0)
                throw new InvalidOperationException("Gere a chave da eleição (tela Urna) antes de abrir a votação.");

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            string headBefore = _vault.Log.HeadHash();

            using Microsoft.Data.Sqlite.SqliteTransaction tx = _vault.Connection.BeginTransaction();
            SqlHelper.Exec(_vault.Connection, tx, "UPDATE eleicao SET estado = 'ABERTA' WHERE id = 1;");
            _vault.Log.Append(tx, session.Login, "ELEICAO_ABERTA",
                $"Confirmada por {first.Login} e {second.Login}. Chapas: {slates}. Eleitores aptos: {eligible}. " +
                $"Hash do log antes desta ação: {headBefore}.");
            tx.Commit();

            return new CeremonyResult(_vault.Log.HeadHash(), first.Login, second.Login);
        }
    }

    /// <summary>ABERTA → ENCERRADA. Não permite encerrar com eleitor liberado que ainda não votou.</summary>
    public CeremonyResult Close(Session session, string passwordA, string passwordB)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.OpenCloseElection);

            if (ElectionStateMapping.Read(_vault.Connection) != ElectionState.Open)
                throw new InvalidOperationException("A votação não está aberta.");

            long released = SqlHelper.ScalarLong(_vault.Connection, null,
                "SELECT count(*) FROM eleitor WHERE status = 'LIBERADO';");
            if (released > 0)
                throw new InvalidOperationException(
                    $"Há {released} eleitor(es) liberado(s) que ainda não votaram. Conclua ou cancele a liberação antes de encerrar.");

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            string headBefore = _vault.Log.HeadHash();

            using Microsoft.Data.Sqlite.SqliteTransaction tx = _vault.Connection.BeginTransaction();
            SqlHelper.Exec(_vault.Connection, tx, "UPDATE eleicao SET estado = 'ENCERRADA' WHERE id = 1;");
            _vault.Log.Append(tx, session.Login, "ELEICAO_ENCERRADA",
                $"Confirmada por {first.Login} e {second.Login}. Hash do log antes desta ação: {headBefore}.");
            tx.Commit();

            return new CeremonyResult(_vault.Log.HeadHash(), first.Login, second.Login);
        }
    }
}
