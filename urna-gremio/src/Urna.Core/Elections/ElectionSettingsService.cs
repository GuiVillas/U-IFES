using Microsoft.Data.Sqlite;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Elections;

/// <summary>Configurações da eleição.</summary>
/// <param name="ShowVoterName">Mostrar nome e turma do aluno ao mesário na tela de aprovação (padrão: sim; sem dados cadastrados, aparece só a matrícula).</param>
/// <param name="AllowOnSiteAdd">Permitir incluir eleitor na hora (padrão: sim).</param>
/// <param name="BallotDigits">Dígitos do número da chapa (padrão: 2; suporta de 1 a 6).</param>
/// <param name="AllowBlankVote">Botão de voto em branco na urna: sempre ligado (regra da comissão; não há como desligar).</param>
public sealed record ElectionSettings(
    string Name,
    ElectionState State,
    bool ShowVoterName,
    bool AllowOnSiteAdd,
    int BallotDigits,
    bool AllowBlankVote);

/// <summary>Leitura e alteração das configurações. Alterar exige master e eleição em preparação.</summary>
public sealed class ElectionSettingsService
{
    public const int MinBallotDigits = 1;
    public const int MaxBallotDigits = 6;

    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public ElectionSettingsService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    private object Gate => _vault.SyncRoot;

    /// <summary>Lê as configurações atuais (não são segredo; não exige sessão).</summary>
    public ElectionSettings Get()
    {
        lock (Gate)
        {
            using SqliteCommand cmd = _vault.Connection.CreateCommand();
            cmd.CommandText =
                "SELECT nome, estado, exibir_nome_mesario, permitir_inclusao_na_hora, digitos_chapa, " +
                "permitir_voto_branco FROM eleicao WHERE id = 1;";
            using SqliteDataReader r = cmd.ExecuteReader();
            if (!r.Read())
                throw new InvalidDataException("Eleição não encontrada no banco.");

            return new ElectionSettings(
                r.GetString(0),
                ElectionStateMapping.FromDb(r.GetString(1)),
                r.GetInt64(2) == 1,
                r.GetInt64(3) == 1,
                (int)r.GetInt64(4),
                r.GetInt64(5) == 1);
        }
    }

    public void SetShowVoterName(Session session, bool show) =>
        SetFlag(session, "exibir_nome_mesario", "exibir_nome_mesario", show);

    public void SetAllowOnSiteAdd(Session session, bool allowed) =>
        SetFlag(session, "permitir_inclusao_na_hora", "inclusao_na_hora", allowed);

    /// <summary>
    /// Muda a quantidade de dígitos do número da chapa. Só vale sem nenhuma chapa cadastrada
    /// (para nenhum número ficar com tamanho errado).
    /// </summary>
    public void SetBallotDigits(Session session, int digits)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);
            ElectionStateMapping.RequirePreparation(_vault.Connection);

            if (digits < MinBallotDigits || digits > MaxBallotDigits)
                throw new ArgumentOutOfRangeException(nameof(digits),
                    $"O número da chapa pode ter de {MinBallotDigits} a {MaxBallotDigits} dígitos.");

            if (SqlHelper.ScalarLong(_vault.Connection, null, "SELECT count(*) FROM chapa;") > 0)
                throw new InvalidOperationException(
                    "Remova as chapas cadastradas antes de mudar a quantidade de dígitos.");

            int old = Get().BallotDigits;

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            SqlHelper.Exec(_vault.Connection, tx, "UPDATE eleicao SET digitos_chapa = $d WHERE id = 1;", ("$d", digits));
            _vault.Log.Append(tx, session.Login, "CONFIG_ALTERADA", $"digitos_chapa: {old} -> {digits}.");
            tx.Commit();
        }
    }

    private void SetFlag(Session session, string column, string label, bool value)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);
            ElectionStateMapping.RequirePreparation(_vault.Connection);

            long old = SqlHelper.ScalarLong(_vault.Connection, null, $"SELECT {column} FROM eleicao WHERE id = 1;");

            using SqliteTransaction tx = _vault.Connection.BeginTransaction();
            SqlHelper.Exec(_vault.Connection, tx, $"UPDATE eleicao SET {column} = $v WHERE id = 1;",
                ("$v", value ? 1 : 0));
            _vault.Log.Append(tx, session.Login, "CONFIG_ALTERADA",
                $"{label}: {(old == 1 ? "sim" : "não")} -> {(value ? "sim" : "não")}.");
            tx.Commit();
        }
    }
}
