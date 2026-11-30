using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Security;
using Urna.Core.Slates;
using Urna.Core.Storage;
using Urna.Core.Users;
using Urna.Core.Voting;

namespace Urna.Core.Elections;

/// <summary>Votação de uma chapa na apuração.</summary>
public sealed record SlateCount(string Number, string Name, string? Fiscal, int Votes, double ValidPercent);

/// <summary>Eleitor incluído na hora (para transparência na ata).</summary>
public sealed record OnSiteVoterSummary(string Registration, string? Name, string? Justification);

/// <summary>
/// Resultado completo da apuração. Segue as regras da Comissão Eleitoral (AGENTS.md §3.1):
/// <list type="bullet">
/// <item>Nulo cancela o voto (não entra nos votos válidos; aparece à parte).</item>
/// <item>Branco é oposição (entra nos votos válidos = chapas + brancos).</item>
/// <item>Se brancos &gt; 50% dos votos válidos (estritamente maior), a eleição é ANULADA.</item>
/// </list>
/// </summary>
public sealed record ElectionCountResult(
    string ElectionName,
    string KeyFingerprint,
    string CountedAt,
    string FirstMaster,
    string SecondMaster,
    string HeadHash,
    int TotalSealedVotes,
    int TotalVotersMarkedVoted,
    int ValidVotes,
    int BlankVotes,
    int NullVotes,
    double BlankValidPercent,
    bool IsAnnulledByBlankMajority,
    bool HasTie,
    string? WinnerNumber,
    string? WinnerName,
    string OutcomeTitle,
    string OutcomeReason,
    IReadOnlyList<SlateCount> Slates,
    IReadOnlyList<OnSiteVoterSummary> OnSiteVoters,
    IReadOnlyList<string> MasterNames);

/// <summary>
/// Apuração dos votos selados coletados da urna e emissão da Zerésima e do Relatório Final / Ata.
/// </summary>
public sealed class ElectionCountService
{
    public const string DefaultLegalText =
        "A presente eleição e sua apuração observaram a Lei nº 7.398/1985 (Lei do Grêmio Livre), que assegura a organização " +
        "independente dos estudantes e a escolha de seus dirigentes por voto direto e secreto, bem como o regimento eleitoral " +
        "aplicável e a Lei nº 13.709/2018 (Lei Geral de Proteção de Dados Pessoais — LGPD), garantindo-se a separação absoluta " +
        "entre o registro de comparecimento por matrícula e os votos depositados na urna eletrônica.";

    private readonly ElectionVault _vault;
    private readonly UserService _users;
    private readonly ElectionKeyService _keys;
    private readonly SlateService _slates;

    public ElectionCountService(
        ElectionVault vault, UserService users, ElectionKeyService keys, SlateService slates)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _slates = slates ?? throw new ArgumentNullException(nameof(slates));
    }

    private object Gate => _vault.SyncRoot;
    private SqliteConnection Db => _vault.Connection;

    /// <summary>Lê o resultado já apurado (se a eleição já estiver APURADA), ou <c>null</c>.</summary>
    public ElectionCountResult? Get(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ViewLog);
            using SqliteCommand cmd = Db.CreateCommand();
            cmd.CommandText = "SELECT json FROM apuracao WHERE id = 1;";
            object? json = cmd.ExecuteScalar();
            return json is string s ? JsonSerializer.Deserialize<ElectionCountResult>(s) : null;
        }
    }

    /// <summary>
    /// Abre todos os envelopes de 125 bytes com a chave privada da eleição (desbloqueada pelas senhas dos dois masters),
    /// calcula o resultado conforme as regras da Comissão Eleitoral, grava no banco e muda o estado para APURADA.
    /// </summary>
    public (CeremonyResult Ceremony, ElectionCountResult Result) Count(
        Session session, string passwordA, string passwordB, IReadOnlyList<byte[]> envelopes)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        lock (Gate)
        {
            _users.Authorize(session, Permission.OpenCloseElection);

            ElectionState state = ElectionStateMapping.Read(Db);
            if (state != ElectionState.Closed && state != ElectionState.Counted)
                throw new InvalidOperationException("Encerre a votação antes de realizar a apuração.");

            ElectionKeyInfo keyInfo = _keys.Get(session)
                ?? throw new InvalidOperationException("A chave da eleição não foi encontrada.");

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            byte[] privateKey = _keys.UnlockPrivateKey(session, passwordA, passwordB);

            try
            {
                IReadOnlyList<SlateInfo> slates = _slates.ListInternal();
                var countsBySlate = slates.ToDictionary(s => s.Number, _ => 0);
                int blankVotes = 0;
                int nullVotes = 0;

                for (int i = 0; i < envelopes.Count; i++)
                {
                    VoteChoice choice = SealedVote.Open(envelopes[i], privateKey, keyInfo.PublicKey);
                    switch (choice.Kind)
                    {
                        case VoteKind.Slate when countsBySlate.ContainsKey(choice.Number):
                            countsBySlate[choice.Number]++;
                            break;
                        case VoteKind.Blank:
                            blankVotes++;
                            break;
                        default:
                            nullVotes++;
                            break;
                    }
                }

                int slateVotesTotal = countsBySlate.Values.Sum();
                int validVotes = slateVotesTotal + blankVotes;
                double blankPercent = validVotes > 0 ? (blankVotes * 100.0) / validVotes : 0.0;

                // Regra 2 da comissão: Se os brancos passarem de 50% dos votos válidos (estritamente maior), ANULADA.
                bool annulledByBlank = validVotes > 0 && (blankVotes * 2 > validVotes);

                var slateCounts = slates
                    .Select(s =>
                    {
                        int v = countsBySlate[s.Number];
                        double pct = validVotes > 0 ? (v * 100.0) / validVotes : 0.0;
                        return new SlateCount(s.Number, s.Name, s.Fiscal, v, pct);
                    })
                    .OrderByDescending(s => s.Votes)
                    .ThenBy(s => s.Number, StringComparer.Ordinal)
                    .ToList();

                int maxSlateVotes = slateCounts.Count > 0 ? slateCounts[0].Votes : 0;
                var topSlates = slateCounts.Where(s => s.Votes == maxSlateVotes && maxSlateVotes > 0).ToList();
                bool hasTie = !annulledByBlank && topSlates.Count > 1;
                SlateCount? winner = (!annulledByBlank && topSlates.Count == 1) ? topSlates[0] : null;

                string outcomeTitle;
                string outcomeReason;
                if (annulledByBlank)
                {
                    outcomeTitle = "ELEIÇÃO ANULADA";
                    outcomeReason =
                        $"Os votos em branco ({blankVotes} de {validVotes} votos válidos, {blankPercent:0.0}%) ultrapassaram " +
                        "50% dos votos válidos (regra de oposição da Comissão Eleitoral).";
                }
                else if (validVotes == 0 || maxSlateVotes == 0)
                {
                    outcomeTitle = "SEM CHAPA ELEITA";
                    outcomeReason = "Nenhuma chapa recebeu votos válidos.";
                }
                else if (hasTie)
                {
                    string tied = string.Join(", ", topSlates.Select(s => $"{s.Number} ({s.Name})"));
                    outcomeTitle = "EMPATE";
                    outcomeReason = $"Empate no primeiro lugar com {maxSlateVotes} voto(s) entre as chapas: {tied}.";
                }
                else
                {
                    outcomeTitle = $"CHAPA ELEITA: {winner!.Number} — {winner.Name}";
                    outcomeReason = $"Eleita com {winner.Votes} voto(s) ({winner.ValidPercent:0.0}% dos votos válidos).";
                }

                string electionName = (string)SqlHelper.Scalar(Db, null, "SELECT nome FROM eleicao WHERE id = 1;")!;
                int markedVoted = (int)SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE status = 'VOTOU';");
                List<OnSiteVoterSummary> onSite = ReadOnSiteVoters();
                List<string> masters = ReadMasterNames();
                string nowText = AuditLog.FormatTime(DateTimeOffset.UtcNow);
                string headBefore = _vault.Log.HeadHash();

                using SqliteTransaction tx = Db.BeginTransaction();
                SqlHelper.Exec(Db, tx, "UPDATE eleicao SET estado = 'APURADA' WHERE id = 1;");
                LogEntry entry = _vault.Log.Append(tx, session.Login, "ELEICAO_APURADA",
                    $"Confirmada por {first.Login} e {second.Login}. Votos na urna: {envelopes.Count}; " +
                    $"comparecimento (votaram): {markedVoted}; válidos: {validVotes}; brancos: {blankVotes}; nulos: {nullVotes}. " +
                    $"Resultado: {outcomeTitle}. Hash do log antes desta ação: {headBefore}.");
                string headAfter = Convert.ToHexString(entry.Hash);

                var result = new ElectionCountResult(
                    electionName,
                    keyInfo.Fingerprint,
                    nowText,
                    first.Login,
                    second.Login,
                    headAfter,
                    envelopes.Count,
                    markedVoted,
                    validVotes,
                    blankVotes,
                    nullVotes,
                    blankPercent,
                    annulledByBlank,
                    hasTie,
                    winner?.Number,
                    winner?.Name,
                    outcomeTitle,
                    outcomeReason,
                    slateCounts,
                    onSite,
                    masters);

                string json = JsonSerializer.Serialize(result);
                SqlHelper.Exec(Db, tx,
                    "INSERT INTO apuracao (id, json, apurada_em) VALUES (1, $j, $t) " +
                    "ON CONFLICT(id) DO UPDATE SET json = excluded.json, apurada_em = excluded.apurada_em;",
                    ("$j", json), ("$t", nowText));
                tx.Commit();

                return (new CeremonyResult(headAfter, first.Login, second.Login), result);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(privateKey);
            }
        }
    }

    /// <summary>Gera a Zerésima (comprovação de 0 votos antes da abertura) em HTML pronto para imprimir/salvar em PDF.</summary>
    public string BuildZeresimaHtml(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ViewLog);

            string electionName = (string)SqlHelper.Scalar(Db, null, "SELECT nome FROM eleicao WHERE id = 1;")!;
            ElectionState state = ElectionStateMapping.Read(Db);
            int voted = (int)SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE status = 'VOTOU';");
            int released = (int)SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE status = 'LIBERADO';");
            int eligible = (int)SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM eleitor WHERE status = 'APTO';");
            string headHash = _vault.Log.HeadHash();
            string keyFp = _keys.Exists() ? SealedVote.ShortFingerprint(_keys.ReadPublicKey()!) : "(não gerada)";
            IReadOnlyList<SlateInfo> slates = _slates.ListInternal();
            List<string> masters = ReadMasterNames();

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"/>");
            sb.AppendLine($"<title>Zerésima — {H(electionName)}</title>");
            AppendReportStyles(sb);
            sb.AppendLine("</head><body>");
            sb.AppendLine($"<h1>ZERÉSIMA DA ELEIÇÃO — {H(electionName)}</h1>");
            sb.AppendLine($"<p class=\"muted\">Emitida em {DateTimeOffset.Now:dd/MM/yyyy HH:mm:ss} · Situação: {H(state.ToString())}</p>");
            sb.AppendLine("<div class=\"box\">");
            sb.AppendLine($"<p><strong>Eleitores aptos cadastrados:</strong> {eligible}</p>");
            sb.AppendLine($"<p><strong>Eleitores liberados até o momento:</strong> {released}</p>");
            sb.AppendLine($"<p><strong>Votos computados até o momento:</strong> {voted}</p>");
            sb.AppendLine($"<p><strong>Impressão digital da chave da eleição:</strong> <code>{H(keyFp)}</code></p>");
            sb.AppendLine($"<p><strong>Hash da cabeça do registro (log):</strong> <code>{H(headHash)}</code></p>");
            sb.AppendLine("</div>");

            sb.AppendLine("<h2>Chapas cadastradas (0 votos)</h2>");
            sb.AppendLine("<table><thead><tr><th>Número</th><th>Chapa</th><th>Mesário da chapa</th><th>Votos</th></tr></thead><tbody>");
            foreach (SlateInfo s in slates)
            {
                sb.AppendLine($"<tr><td><strong>{H(s.Number)}</strong></td><td>{H(s.Name)}</td><td>{H(s.Fiscal ?? "—")}</td><td>0</td></tr>");
            }
            sb.AppendLine("<tr><td>—</td><td>Votos em branco (oposição)</td><td>—</td><td>0</td></tr>");
            sb.AppendLine("<tr><td>—</td><td>Votos nulos</td><td>—</td><td>0</td></tr>");
            sb.AppendLine("</tbody></table>");

            AppendSignatures(sb, slates.Select(s => (s.Number, s.Name, s.Fiscal)).ToList(), masters);
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }
    }

    /// <summary>Gera o Relatório Final / Ata e Boletim de Urna em HTML pronto para imprimir ou salvar como PDF.</summary>
    public string BuildFinalReportHtml(ElectionCountResult r, string? legalText = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        string legal = string.IsNullOrWhiteSpace(legalText) ? DefaultLegalText : legalText.Trim();

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine($"<title>Ata e Boletim de Urna — {H(r.ElectionName)}</title>");
        AppendReportStyles(sb);
        sb.AppendLine("</head><body>");
        sb.AppendLine($"<h1>ATA E BOLETIM DE URNA — {H(r.ElectionName)}</h1>");
        sb.AppendLine($"<p class=\"muted\">Apuração concluída em {H(r.CountedAt)} (UTC) · Confirmada por {H(r.FirstMaster)} e {H(r.SecondMaster)}</p>");

        string badgeClass = r.IsAnnulledByBlankMajority ? "box danger" : "box ok";
        sb.AppendLine($"<div class=\"{badgeClass}\">");
        sb.AppendLine($"<h2>{H(r.OutcomeTitle)}</h2>");
        sb.AppendLine($"<p>{H(r.OutcomeReason)}</p>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>1. Resultado da votação</h2>");
        sb.AppendLine("<table><thead><tr><th>Número</th><th>Chapa / Opção</th><th>Votos</th><th>% dos Válidos</th></tr></thead><tbody>");
        foreach (SlateCount s in r.Slates)
        {
            sb.AppendLine($"<tr><td><strong>{H(s.Number)}</strong></td><td>{H(s.Name)}</td><td>{s.Votes}</td><td>{s.ValidPercent:0.00}%</td></tr>");
        }
        sb.AppendLine($"<tr><td>—</td><td><strong>Votos em Branco (oposição)</strong></td><td>{r.BlankVotes}</td><td>{r.BlankValidPercent:0.00}%</td></tr>");
        sb.AppendLine($"<tr><td colspan=\"2\"><strong>Total de Votos Válidos (chapas + brancos)</strong></td><td><strong>{r.ValidVotes}</strong></td><td><strong>100,00%</strong></td></tr>");
        sb.AppendLine($"<tr><td>—</td><td>Votos Nulos (cancelados, fora da apuração)</td><td>{r.NullVotes}</td><td>—</td></tr>");
        sb.AppendLine($"<tr><td colspan=\"2\"><strong>Total de Votos Selados na Urna</strong></td><td><strong>{r.TotalSealedVotes}</strong></td><td>—</td></tr>");
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<h2>2. Auditoria e Conferência</h2>");
        sb.AppendLine("<div class=\"box\">");
        bool match = r.TotalSealedVotes == r.TotalVotersMarkedVoted;
        sb.AppendLine($"<p><strong>Eleitores marcados como VOTOU no caderno (mesa):</strong> {r.TotalVotersMarkedVoted}</p>");
        sb.AppendLine($"<p><strong>Votos selados extraídos da urna:</strong> {r.TotalSealedVotes} " +
                      $"({(match ? "CONFERE EXATAMENTE" : "DIVERGÊNCIA — VERIFICAR ATA")})</p>");
        sb.AppendLine($"<p><strong>Impressão digital da chave da eleição:</strong> <code>{H(r.KeyFingerprint)}</code></p>");
        sb.AppendLine($"<p><strong>Hash final da cadeia do registro de auditoria:</strong> <code>{H(r.HeadHash)}</code></p>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>3. Eleitores incluídos na hora</h2>");
        if (r.OnSiteVoters.Count == 0)
        {
            sb.AppendLine("<p>Nenhum eleitor foi incluído na hora durante a votação.</p>");
        }
        else
        {
            sb.AppendLine("<table><thead><tr><th>Matrícula</th><th>Nome</th><th>Justificativa</th></tr></thead><tbody>");
            foreach (OnSiteVoterSummary v in r.OnSiteVoters)
            {
                sb.AppendLine($"<tr><td>{H(v.Registration)}</td><td>{H(v.Name ?? "—")}</td><td>{H(v.Justification ?? "(não informada)")}</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("<h2>4. Declaração Legal</h2>");
        sb.AppendLine($"<p class=\"legal\">{H(legal)}</p>");

        AppendSignatures(sb, r.Slates.Select(s => (s.Number, s.Name, s.Fiscal)).ToList(), r.MasterNames);
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private List<OnSiteVoterSummary> ReadOnSiteVoters()
    {
        var list = new List<OnSiteVoterSummary>();
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = "SELECT matricula, nome, justificativa FROM eleitor WHERE origem = 'NA_HORA' ORDER BY matricula ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new OnSiteVoterSummary(
                r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2)));
        }

        return list;
    }

    private List<string> ReadMasterNames()
    {
        var list = new List<string>();
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = "SELECT nome, login FROM usuario WHERE perfil = 'MASTER' ORDER BY id ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            list.Add($"{r.GetString(0)} ({r.GetString(1)})");
        return list;
    }

    private static void AppendReportStyles(StringBuilder sb)
    {
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Segoe UI',Arial,sans-serif;color:#18212F;max-width:840px;margin:28px auto;padding:0 16px;line-height:1.45;}");
        sb.AppendLine("h1{font-size:22px;border-bottom:2px solid #2B8A3E;padding-bottom:8px;margin-bottom:4px;}");
        sb.AppendLine("h2{font-size:16px;margin-top:24px;margin-bottom:8px;}");
        sb.AppendLine(".muted{color:#5B6678;font-size:13px;margin-top:0;}");
        sb.AppendLine(".box{border:1px solid #BCC5D3;background:#F3F5F8;padding:12px 16px;margin:12px 0;}");
        sb.AppendLine(".box.ok{border-color:#176B3A;background:#E6F4EC;}");
        sb.AppendLine(".box.danger{border-color:#B42318;background:#FDECEA;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;margin:10px 0;font-size:14px;}");
        sb.AppendLine("th,td{border:1px solid #BCC5D3;padding:8px 10px;text-align:left;}");
        sb.AppendLine("th{background:#F3F5F8;}");
        sb.AppendLine("code{font-family:Consolas,monospace;font-size:12.5px;word-break:break-all;}");
        sb.AppendLine(".legal{text-align:justify;font-size:13.5px;border:1px solid #DCE1E9;padding:12px;}");
        sb.AppendLine(".sigs{margin-top:36px;display:grid;grid-template-columns:1fr 1fr;gap:32px 24px;}");
        sb.AppendLine(".sig{border-top:1px solid #18212F;padding-top:6px;font-size:13px;}");
        sb.AppendLine("</style>");
    }

    private static void AppendSignatures(
        StringBuilder sb,
        IReadOnlyList<(string Number, string Name, string? Fiscal)> slates,
        IReadOnlyList<string> masters)
    {
        sb.AppendLine("<h2>Assinaturas</h2>");
        sb.AppendLine("<div class=\"sigs\">");
        foreach (string master in masters)
        {
            sb.AppendLine($"<div class=\"sig\"><strong>Comissão Eleitoral (Master)</strong><br/>{H(master)}</div>");
        }
        foreach (var s in slates)
        {
            string fiscal = string.IsNullOrWhiteSpace(s.Fiscal) ? "(não informado)" : s.Fiscal!;
            sb.AppendLine($"<div class=\"sig\"><strong>Mesário da Chapa {H(s.Number)} — {H(s.Name)}</strong><br/>{H(fiscal)}</div>");
        }
        sb.AppendLine("</div>");
    }

    private static string H(string value) => WebUtility.HtmlEncode(value ?? "");
}
