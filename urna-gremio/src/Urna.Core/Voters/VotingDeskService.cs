using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Elections;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Voters;

/// <summary>Resultado da consulta de uma matrícula na mesa.</summary>
public enum DeskOutcome
{
    /// <summary>Apto: o mesário pode aprovar ou recusar.</summary>
    Ready,
    InvalidFormat,
    NotFound,
    Ineligible,
    AlreadyReleased,
    AlreadyVoted,
    ElectionNotOpen,
}

public sealed record LookupResult(DeskOutcome Outcome, VoterInfo? Voter, string Message)
{
    public bool IsReady => Outcome == DeskOutcome.Ready;
}

/// <summary>Motivos de recusa oferecidos ao mesário.</summary>
public enum RefusalReason
{
    NoDocument,
    OtherStudent,
    Other,
}

/// <summary>Liberação criada na aprovação: o bilhete que vai para a urna e até quando ele vale.</summary>
public sealed record Release(byte[] TicketId, DateTimeOffset ExpiresAt);

/// <summary>O que aconteceu com o aviso de voto concluído vindo da urna.</summary>
public enum CompleteOutcome
{
    Recorded,
    UnknownTicket,

    /// <summary>O bilhete existe mas não estava ativo (cancelado ou já concluído).</summary>
    NotActive,
}

/// <summary>Um atendimento recente da mesa (aprovação, recusa ou liberação cancelada), lido do log.</summary>
public sealed record DeskEvent(long Seq, string DataHora, string Usuario, string Acao, string Detalhes);

/// <summary>
/// Fluxo da mesa (mesário): consulta a matrícula, aprova ou recusa. Só com a votação ABERTA.
/// A aprovação passa o eleitor de APTO para LIBERADO (a urna entra na Fase 4). Aprovações e recusas vão para o log.
/// </summary>
public sealed class VotingDeskService
{
    public const int MaxNoteLength = 200;

    /// <summary>Quanto tempo um bilhete vale depois da aprovação (decisão do dono: 10 minutos).</summary>
    public static readonly TimeSpan TicketValidity = TimeSpan.FromMinutes(10);

    private readonly ElectionVault _vault;
    private readonly UserService _users;
    private readonly Func<DateTimeOffset> _clock;

    public VotingDeskService(ElectionVault vault, UserService users, Func<DateTimeOffset>? clock = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private object Gate => _vault.SyncRoot;

    private SqliteConnection Db => _vault.Connection;

    public static string ReasonText(RefusalReason reason) => reason switch
    {
        RefusalReason.NoDocument => "Sem documento de identificação",
        RefusalReason.OtherStudent => "Matrícula de outro aluno",
        RefusalReason.Other => "Outro motivo",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    /// <summary>
    /// Consulta a matrícula. Não grava nada. Se a opção "mostrar dados do aluno" estiver desligada,
    /// o resultado traz só a matrícula (nome, turma e extras são removidos aqui, no Core).
    /// </summary>
    public LookupResult Lookup(Session session, string registration)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);

            if (ElectionStateMapping.Read(Db) != ElectionState.Open)
                return new LookupResult(DeskOutcome.ElectionNotOpen, null, "A votação não está aberta.");

            if (!VoterRules.TryNormalizeRegistration(registration, out string reg, out string error))
                return new LookupResult(DeskOutcome.InvalidFormat, null, error.Length > 0 ? error : "Matrícula inválida.");

            VoterInfo? voter = ReadByRegistration(reg);
            if (voter is null)
                return new LookupResult(DeskOutcome.NotFound, null, "Matrícula não encontrada na lista de eleitores.");

            voter = ApplyPrivacy(voter);
            return voter.Status switch
            {
                VoterStatus.Eligible => new LookupResult(DeskOutcome.Ready, voter, "Eleitor apto a votar."),
                VoterStatus.Ineligible => new LookupResult(DeskOutcome.Ineligible, voter, "Eleitor inapto: não pode votar."),
                VoterStatus.Released => new LookupResult(DeskOutcome.AlreadyReleased, voter, ReleasedMessage(voter.Id)),
                VoterStatus.Voted => new LookupResult(DeskOutcome.AlreadyVoted, voter, "Este eleitor já votou."),
                _ => throw new InvalidDataException("Situação de eleitor desconhecida."),
            };
        }
    }

    /// <summary>
    /// Aprova: APTO vira LIBERADO, cria o bilhete de uso único (válido por <see cref="TicketValidity"/>) e grava no log.
    /// Quem chama deve enviar o bilhete à urna; se a urna não aceitar, chame <see cref="AbortRelease"/>.
    /// O bilhete não carrega dados do eleitor.
    /// </summary>
    public Release Approve(Session session, long voterId)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);
            VoterInfo voter = RequireEligibleAndOpen(voterId);

            byte[] ticket = RandomNumberGenerator.GetBytes(ProtocolCodec.TicketLength);
            DateTimeOffset now = _clock();
            DateTimeOffset expires = now + TicketValidity;

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = 'LIBERADO' WHERE id = $id AND status = 'APTO';",
                ("$id", voterId));
            SqlHelper.Exec(Db, tx,
                "INSERT INTO liberacao (eleitor_id, bilhete, criada_em, expira_em, situacao) " +
                "VALUES ($v, $t, $c, $e, 'ATIVA');",
                ("$v", voterId), ("$t", ticket), ("$c", AuditLog.FormatTime(now)), ("$e", AuditLog.FormatTime(expires)));
            _vault.Log.Append(tx, session.Login, "VOTO_APROVADO", $"Matrícula: {voter.Registration}.");
            tx.Commit();

            return new Release(ticket, expires);
        }
    }

    /// <summary>A urna não aceitou (ou não respondeu): desfaz a aprovação, o eleitor volta a apto.</summary>
    public void AbortRelease(Session session, byte[] ticketId, string reason)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);

            (long Id, long VoterId)? row = ReadActiveRelease(ticketId);
            if (row is null)
                return;

            VoterInfo? voter = ReadById(row.Value.VoterId);
            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE liberacao SET situacao = 'CANCELADA' WHERE id = $id;", ("$id", row.Value.Id));
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = 'APTO' WHERE id = $id AND status = 'LIBERADO';",
                ("$id", row.Value.VoterId));
            _vault.Log.Append(tx, session.Login, "LIBERACAO_FALHOU",
                $"Matrícula: {voter?.Registration}. Motivo: {reason}.");
            tx.Commit();
        }
    }

    /// <summary>
    /// A urna avisou que o voto do bilhete foi gravado: LIBERADO vira VOTOU. Ação do sistema (sem sessão): só deve ser
    /// chamada por quem recebeu a mensagem pelo canal seguro.
    /// </summary>
    public CompleteOutcome CompleteVote(byte[] ticketId)
    {
        lock (Gate)
        {
            (long Id, long VoterId)? row = ReadActiveRelease(ticketId);
            if (row is null)
            {
                bool known = SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM liberacao WHERE bilhete = $t;",
                    ("$t", ticketId)) > 0;
                _vault.Log.Append("sistema", "VOTO_CONCLUIDO_CONFLITO",
                    known ? "A urna concluiu um voto de bilhete que não estava ativo."
                          : "A urna concluiu um voto com bilhete desconhecido.");
                return known ? CompleteOutcome.NotActive : CompleteOutcome.UnknownTicket;
            }

            VoterInfo? voter = ReadById(row.Value.VoterId);
            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE liberacao SET situacao = 'CONCLUIDA' WHERE id = $id;", ("$id", row.Value.Id));
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = 'VOTOU' WHERE id = $id AND status = 'LIBERADO';",
                ("$id", row.Value.VoterId));
            _vault.Log.Append(tx, "sistema", "VOTO_CONCLUIDO", $"Matrícula: {voter?.Registration}.");
            tx.Commit();
            return CompleteOutcome.Recorded;
        }
    }

    /// <summary>Recusa: o eleitor continua APTO e o motivo vai para o log.</summary>
    public void Refuse(Session session, long voterId, RefusalReason reason, string? note = null)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);

            string cleanNote = (note ?? string.Empty).Trim();
            if (cleanNote.Length > MaxNoteLength)
                throw new ArgumentException($"A observação pode ter no máximo {MaxNoteLength} caracteres.");
            if (reason == RefusalReason.Other && cleanNote.Length == 0)
                throw new ArgumentException("Descreva o motivo da recusa.");

            VoterInfo voter = RequireEligibleAndOpen(voterId);

            string details = $"Matrícula: {voter.Registration}. Motivo: {ReasonText(reason)}" +
                             (cleanNote.Length > 0 ? $" ({cleanNote})." : ".");

            using SqliteTransaction tx = Db.BeginTransaction();
            _vault.Log.Append(tx, session.Login, "VOTO_RECUSADO", details);
            tx.Commit();
        }
    }

    /// <summary>
    /// Cancela uma liberação (eleitor desistiu, bilhete expirou ou a urna falhou): LIBERADO volta a APTO. Só master, com motivo.
    /// Devolve o bilhete cancelado (para avisar a urna) ou <c>null</c>.
    /// </summary>
    public byte[]? CancelRelease(Session session, long voterId, string reason)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageVoters);

            string cleanReason = (reason ?? string.Empty).Trim();
            if (cleanReason.Length == 0)
                throw new ArgumentException("Informe o motivo do cancelamento.");
            if (cleanReason.Length > MaxNoteLength)
                throw new ArgumentException($"O motivo pode ter no máximo {MaxNoteLength} caracteres.");

            RequireOpen();
            VoterInfo voter = ReadById(voterId) ?? throw new InvalidOperationException("Eleitor não encontrado.");
            if (voter.Status != VoterStatus.Released)
                throw new InvalidOperationException("Este eleitor não está com a votação liberada.");

            byte[]? ticket = SqlHelper.Scalar(Db, null,
                "SELECT bilhete FROM liberacao WHERE eleitor_id = $v AND situacao = 'ATIVA' ORDER BY id DESC LIMIT 1;",
                ("$v", voterId)) as byte[];

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE liberacao SET situacao = 'CANCELADA' WHERE eleitor_id = $v AND situacao = 'ATIVA';",
                ("$v", voterId));
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = 'APTO' WHERE id = $id AND status = 'LIBERADO';",
                ("$id", voterId));
            _vault.Log.Append(tx, session.Login, "LIBERACAO_CANCELADA",
                $"Matrícula: {voter.Registration}. Motivo: {cleanReason}.");
            tx.Commit();
            return ticket;
        }
    }

    /// <summary>
    /// Confirma como VOTOU todos os eleitores atualmente com situação LIBERADO (reconciliação quando os votos foram
    /// gravados na urna mas o aviso de conclusão não chegou ao notebook). Exige as senhas dos DOIS masters e grava no log.
    /// </summary>
    public (CeremonyResult Ceremony, int UpdatedCount) CompleteAllReleasedManually(
        Session session, string passwordA, string passwordB, string reason)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.OpenCloseElection);

            string cleanReason = (reason ?? string.Empty).Trim();
            if (cleanReason.Length == 0)
                throw new ArgumentException("Informe o motivo da reconciliação.");
            if (cleanReason.Length > MaxNoteLength)
                throw new ArgumentException($"O motivo pode ter no máximo {MaxNoteLength} caracteres.");

            RequireOpen();

            int releasedCount = (int)SqlHelper.ScalarLong(Db, null,
                "SELECT count(*) FROM eleitor WHERE status = 'LIBERADO';");
            if (releasedCount == 0)
                throw new InvalidOperationException("Não há eleitores liberados pendentes para reconciliar.");

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            string headBefore = _vault.Log.HeadHash();

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx,
                "UPDATE liberacao SET situacao = 'CONCLUIDA' " +
                "WHERE situacao = 'ATIVA' AND eleitor_id IN (SELECT id FROM eleitor WHERE status = 'LIBERADO');");
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = 'VOTOU' WHERE status = 'LIBERADO';");
            _vault.Log.Append(tx, session.Login, "VOTOS_CONCLUIDOS_MANUAL",
                $"Confirmada por {first.Login} e {second.Login}. Eleitores reconciliados: {releasedCount}. " +
                $"Motivo: {cleanReason}. Hash do log antes desta ação: {headBefore}.");
            tx.Commit();

            return (new CeremonyResult(_vault.Log.HeadHash(), first.Login, second.Login), releasedCount);
        }
    }

    /// <summary>Contagens para a tela da mesa (o mesário não tem acesso à lista de eleitores).</summary>
    public VoterCounts GetCounts(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);

            int eligible = 0, released = 0, voted = 0, ineligible = 0;
            using SqliteCommand cmd = Db.CreateCommand();
            cmd.CommandText = "SELECT status, count(*) FROM eleitor GROUP BY status;";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                int count = (int)r.GetInt64(1);
                switch (VoterMapping.StatusFromDb(r.GetString(0)))
                {
                    case VoterStatus.Eligible: eligible = count; break;
                    case VoterStatus.Released: released = count; break;
                    case VoterStatus.Voted: voted = count; break;
                    case VoterStatus.Ineligible: ineligible = count; break;
                }
            }

            return new VoterCounts(eligible + released + voted + ineligible, eligible, released, voted, ineligible, 0);
        }
    }

    /// <summary>Atendimentos mais recentes da mesa (aprovações, recusas e cancelamentos), do mais novo ao mais antigo.</summary>
    public IReadOnlyList<DeskEvent> Recent(Session session, int limit = 20)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AuthorizeVoter);

            var events = new List<DeskEvent>();
            using SqliteCommand cmd = Db.CreateCommand();
            cmd.CommandText =
                "SELECT seq, data_hora, usuario, acao, detalhes FROM log_auditoria " +
                "WHERE acao IN ('VOTO_APROVADO', 'VOTO_RECUSADO', 'LIBERACAO_CANCELADA', 'LIBERACAO_FALHOU', 'VOTO_CONCLUIDO', 'VOTOS_CONCLUIDOS_MANUAL') " +
                "ORDER BY seq DESC LIMIT $limit;";
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                events.Add(new DeskEvent(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));
            return events;
        }
    }

    // ------------------------------------------------------------------------------------------

    private (long Id, long VoterId)? ReadActiveRelease(byte[] ticketId)
    {
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = "SELECT id, eleitor_id FROM liberacao WHERE bilhete = $t AND situacao = 'ATIVA';";
        cmd.Parameters.AddWithValue("$t", ticketId);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetInt64(1)) : null;
    }

    private string ReleasedMessage(long voterId)
    {
        object? expires = SqlHelper.Scalar(Db, null,
            "SELECT expira_em FROM liberacao WHERE eleitor_id = $v AND situacao = 'ATIVA' ORDER BY id DESC LIMIT 1;",
            ("$v", voterId));
        if (expires is string text
            && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset when)
            && _clock() >= when)
        {
            return "A liberação deste eleitor expirou (passaram de 10 minutos sem votar). O master pode cancelá-la.";
        }

        return "Este eleitor já foi liberado e ainda não votou.";
    }

    private void RequireOpen()
    {
        if (ElectionStateMapping.Read(Db) != ElectionState.Open)
            throw new InvalidOperationException("A votação não está aberta.");
    }

    private VoterInfo RequireEligibleAndOpen(long voterId)
    {
        RequireOpen();
        VoterInfo voter = ReadById(voterId) ?? throw new InvalidOperationException("Eleitor não encontrado.");
        return voter.Status switch
        {
            VoterStatus.Eligible => voter,
            VoterStatus.Ineligible => throw new InvalidOperationException("Eleitor inapto: não pode votar."),
            VoterStatus.Released => throw new InvalidOperationException("Este eleitor já foi liberado."),
            VoterStatus.Voted => throw new InvalidOperationException("Este eleitor já votou."),
            _ => throw new InvalidDataException("Situação de eleitor desconhecida."),
        };
    }

    private VoterInfo ApplyPrivacy(VoterInfo voter)
    {
        object? flag = SqlHelper.Scalar(Db, null, "SELECT exibir_nome_mesario FROM eleicao WHERE id = 1;");
        bool show = Convert.ToInt64(flag) == 1;
        return show
            ? voter with { Justification = null }
            : voter with
            {
                Name = null,
                Turma = null,
                Justification = null,
                Extras = new Dictionary<string, string>(),
            };
    }

    private VoterInfo? ReadByRegistration(string registration) => ReadOne("WHERE matricula = $v", registration);

    private VoterInfo? ReadById(long id) => ReadOne("WHERE id = $v", id);

    private VoterInfo? ReadOne(string where, object value)
    {
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = VoterService.SelectColumns + " " + where + ";";
        cmd.Parameters.AddWithValue("$v", value);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? VoterService.ReadRow(r) : null;
    }
}
