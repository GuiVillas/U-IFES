using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Elections;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Voters;

/// <summary>
/// Lista de eleitores: cadastro manual, importação de CSV, inclusão na hora, edição, aptidão e busca.
/// Só master. Tudo é travado quando a eleição sai da preparação, exceto a inclusão na hora (votação aberta).
/// </summary>
public sealed class VoterService
{
    public const int DefaultSearchLimit = 100;
    public const int MaxSearchLimit = 1000;

    internal const string SelectColumns =
        "SELECT id, matricula, nome, turma, origem, status, justificativa, extras_json FROM eleitor";

    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public VoterService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    private object Gate => _vault.SyncRoot;

    private SqliteConnection Db => _vault.Connection;

    // ------------------------------------------------------------------------------------------
    // Cadastro
    // ------------------------------------------------------------------------------------------

    /// <summary>Cadastro manual (eleição em preparação).</summary>
    public VoterInfo Create(Session session, string registration, string? name = null, string? turma = null)
    {
        lock (Gate)
        {
            PrepareManagement(session);

            string reg = VoterRules.NormalizeRegistration(registration);
            string? cleanName = VoterRules.NormalizeName(name);
            string? cleanTurma = VoterRules.NormalizeTurma(turma);

            if (RegistrationExists(reg))
                throw new InvalidOperationException("Esta matrícula já está cadastrada.");

            using SqliteTransaction tx = Db.BeginTransaction();
            long id = Insert(tx, reg, cleanName, cleanTurma, null, VoterOrigin.Manual, null);
            _vault.Log.Append(tx, session.Login, "ELEITOR_CADASTRADO", $"Matrícula: {reg}.");
            tx.Commit();

            return ReadOne("WHERE id = $id", ("$id", id))!;
        }
    }

    /// <summary>
    /// Inclusão na hora, último recurso: só com a votação ABERTA, com a opção ligada e por um master.
    /// A justificativa é opcional; vai para o log (e para a ata, na Fase 6).
    /// </summary>
    public VoterInfo AddOnSite(
        Session session, string registration, string? name = null, string? turma = null, string? justification = null)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.AddVoterOnSite);

            if (ElectionStateMapping.Read(Db) != ElectionState.Open)
                throw new InvalidOperationException("A inclusão na hora só é possível com a votação aberta.");
            if (SqlHelper.ScalarLong(Db, null, "SELECT permitir_inclusao_na_hora FROM eleicao WHERE id = 1;") != 1)
                throw new InvalidOperationException("A inclusão de eleitor na hora está desativada nesta eleição.");

            string reg = VoterRules.NormalizeRegistration(registration);
            string? cleanName = VoterRules.NormalizeName(name);
            string? cleanTurma = VoterRules.NormalizeTurma(turma);
            string? cleanJustification = VoterRules.NormalizeJustification(justification);

            if (RegistrationExists(reg))
                throw new InvalidOperationException("Esta matrícula já está cadastrada.");

            using SqliteTransaction tx = Db.BeginTransaction();
            long id = Insert(tx, reg, cleanName, cleanTurma, null, VoterOrigin.OnSite, cleanJustification);
            _vault.Log.Append(tx, session.Login, "ELEITOR_NA_HORA",
                $"Matrícula: {reg}; justificativa: {cleanJustification ?? "(não informada)"}.");
            tx.Commit();

            return ReadOne("WHERE id = $id", ("$id", id))!;
        }
    }

    /// <summary>Altera nome e turma (a matrícula não muda: remova e cadastre de novo).</summary>
    public VoterInfo Update(Session session, long id, string? name, string? turma)
    {
        lock (Gate)
        {
            PrepareManagement(session);

            VoterInfo voter = ReadOne("WHERE id = $id", ("$id", id))
                ?? throw new InvalidOperationException("Eleitor não encontrado.");
            string? cleanName = VoterRules.NormalizeName(name);
            string? cleanTurma = VoterRules.NormalizeTurma(turma);

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET nome = $name, turma = $turma WHERE id = $id;",
                ("$name", cleanName), ("$turma", cleanTurma), ("$id", id));
            _vault.Log.Append(tx, session.Login, "ELEITOR_ALTERADO", $"Matrícula: {voter.Registration}.");
            tx.Commit();

            return ReadOne("WHERE id = $id", ("$id", id))!;
        }
    }

    /// <summary>
    /// Marca como inapto (nunca poderá ser liberado) ou volta a apto. Só vale para quem ainda não foi
    /// liberado nem votou, e só na preparação.
    /// </summary>
    public void SetEligible(Session session, long id, bool eligible)
    {
        lock (Gate)
        {
            PrepareManagement(session);

            VoterInfo voter = ReadOne("WHERE id = $id", ("$id", id))
                ?? throw new InvalidOperationException("Eleitor não encontrado.");
            if (voter.Status is not (VoterStatus.Eligible or VoterStatus.Ineligible))
                throw new InvalidOperationException("Este eleitor já foi liberado ou já votou.");

            VoterStatus target = eligible ? VoterStatus.Eligible : VoterStatus.Ineligible;

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE eleitor SET status = $status WHERE id = $id;",
                ("$status", VoterMapping.ToDb(target)), ("$id", id));
            _vault.Log.Append(tx, session.Login, "ELEITOR_APTIDAO",
                $"Matrícula: {voter.Registration}: {(eligible ? "apto" : "inapto")}.");
            tx.Commit();
        }
    }

    public void Delete(Session session, long id)
    {
        lock (Gate)
        {
            PrepareManagement(session);

            VoterInfo voter = ReadOne("WHERE id = $id", ("$id", id))
                ?? throw new InvalidOperationException("Eleitor não encontrado.");

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "DELETE FROM eleitor WHERE id = $id;", ("$id", id));
            _vault.Log.Append(tx, session.Login, "ELEITOR_REMOVIDO", $"Matrícula: {voter.Registration}.");
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------------------------------
    // Importação de CSV (duas etapas)
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Etapa 1: lê o CSV e mostra o que daria certo e o que não. <b>Não grava nada.</b>
    /// Erros que impedem ler o arquivo viram <see cref="InvalidDataException"/>.
    /// </summary>
    public ImportPreview PreviewImport(Session session, byte[] csvFile)
    {
        ArgumentNullException.ThrowIfNull(csvFile);

        lock (Gate)
        {
            PrepareManagement(session);

            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (SqliteCommand cmd = Db.CreateCommand())
            {
                cmd.CommandText = "SELECT matricula FROM eleitor;";
                using SqliteDataReader r = cmd.ExecuteReader();
                while (r.Read())
                    existing.Add(r.GetString(0));
            }

            return VoterImporter.Analyze(csvFile, existing);
        }
    }

    /// <summary>
    /// Etapa 2: grava as linhas válidas da pré-visualização, tudo de uma vez (ou nada, se algo falhar).
    /// Linhas com erro não entram; matrículas que passaram a existir nesse meio-tempo são ignoradas.
    /// </summary>
    public ImportResult CommitImport(Session session, ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);

        lock (Gate)
        {
            PrepareManagement(session);

            int imported = 0;
            int skipped = 0;

            using SqliteTransaction tx = Db.BeginTransaction();
            foreach (ImportRow row in preview.Valid)
            {
                // Confere de novo: a pré-visualização é só um objeto em memória.
                string reg = VoterRules.NormalizeRegistration(row.Registration);
                string? name = VoterRules.NormalizeName(row.Name);
                string? turma = VoterRules.NormalizeTurma(row.Turma);
                string? extras = VoterImporter.SerializeExtras(row.Extras);

                long already = SqlHelper.ScalarLong(Db, tx,
                    "SELECT count(*) FROM eleitor WHERE matricula = $m;", ("$m", reg));
                if (already > 0)
                {
                    skipped++;
                    continue;
                }

                Insert(tx, reg, name, turma, extras, VoterOrigin.Imported, null);
                imported++;
            }

            int errors = preview.ErrorCount;
            _vault.Log.Append(tx, session.Login, "ELEITORES_IMPORTADOS",
                $"Importados: {imported}; ignorados (já cadastrados): {skipped}; linhas com erro não importadas: {errors}.");
            tx.Commit();

            return new ImportResult(imported, skipped, errors);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Consulta (somente master por enquanto; a busca do mesário é da Fase 2)
    // ------------------------------------------------------------------------------------------

    public VoterInfo? Get(Session session, long id)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageVoters);
            return ReadOne("WHERE id = $id", ("$id", id));
        }
    }

    public VoterInfo? FindByRegistration(Session session, string registration)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageVoters);

            if (!VoterRules.TryNormalizeRegistration(registration, out string reg, out _))
                return null;
            return ReadOne("WHERE matricula = $m", ("$m", reg));
        }
    }

    /// <summary>Busca por parte da matrícula ou do nome (sem texto, devolve os primeiros por matrícula).</summary>
    public IReadOnlyList<VoterInfo> Search(Session session, string? text = null, int limit = DefaultSearchLimit)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageVoters);

            limit = Math.Clamp(limit, 1, MaxSearchLimit);
            string trimmed = (text ?? string.Empty).Trim();

            var voters = new List<VoterInfo>();
            using SqliteCommand cmd = Db.CreateCommand();
            if (trimmed.Length == 0)
            {
                cmd.CommandText = SelectColumns + " ORDER BY matricula ASC LIMIT $limit;";
            }
            else
            {
                string pattern = "%" + trimmed.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                cmd.CommandText = SelectColumns +
                    " WHERE matricula LIKE $p ESCAPE '\\' OR nome LIKE $p ESCAPE '\\' ORDER BY matricula ASC LIMIT $limit;";
                cmd.Parameters.AddWithValue("$p", pattern);
            }

            cmd.Parameters.AddWithValue("$limit", limit);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                voters.Add(ReadRow(r));
            return voters;
        }
    }

    public VoterCounts GetCounts(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageVoters);

            int eligible = 0, released = 0, voted = 0, ineligible = 0;
            using (SqliteCommand cmd = Db.CreateCommand())
            {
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
            }

            int onSite = (int)SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE origem = 'NA_HORA';");
            return new VoterCounts(eligible + released + voted + ineligible, eligible, released, voted, ineligible, onSite);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Internos (sempre dentro do lock; leituras fora de transações abertas)
    // ------------------------------------------------------------------------------------------

    private void PrepareManagement(Session session)
    {
        _users.Authorize(session, Permission.ManageVoters);
        ElectionStateMapping.RequirePreparation(Db);
    }

    private bool RegistrationExists(string registration) =>
        SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE matricula = $m;", ("$m", registration)) > 0;

    private long Insert(
        SqliteTransaction tx, string registration, string? name, string? turma, string? extrasJson,
        VoterOrigin origin, string? justification)
    {
        string now = AuditLog.FormatTime(DateTimeOffset.UtcNow);
        SqlHelper.Exec(Db, tx,
            "INSERT INTO eleitor (matricula, nome, turma, extras_json, origem, status, justificativa, criado_em) " +
            "VALUES ($m, $name, $turma, $extras, $origin, 'APTO', $just, $time);",
            ("$m", registration), ("$name", name), ("$turma", turma), ("$extras", extrasJson),
            ("$origin", VoterMapping.ToDb(origin)), ("$just", justification), ("$time", now));
        return SqlHelper.ScalarLong(Db, tx, "SELECT last_insert_rowid();");
    }

    private VoterInfo? ReadOne(string whereClause, params (string Name, object? Value)[] args)
    {
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = SelectColumns + " " + whereClause + ";";
        foreach ((string name, object? value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    internal static VoterInfo ReadRow(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3),
        VoterMapping.OriginFromDb(r.GetString(4)),
        VoterMapping.StatusFromDb(r.GetString(5)),
        r.IsDBNull(6) ? null : r.GetString(6),
        VoterImporter.ParseExtras(r.IsDBNull(7) ? null : r.GetString(7)));
}
