using System.Text;
using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Protocol;
using Urna.Core.Security;

namespace Urna.Admin.ViewModels;

public sealed record InfoRow(string Label, string Value);

public sealed record SlateCountRow(string Number, string Name, int Votes, string PercentText);

public sealed class HomePageViewModel : ScreenViewModel
{
    private readonly AppState _state;
    private IReadOnlyList<InfoRow> _rows = Array.Empty<InfoRow>();
    private ElectionState _electionState;
    private ElectionCountResult? _countResult;
    private string _legalText = ElectionCountService.DefaultLegalText;
    private int _releasedCount;
    private int _votedCount;

    public HomePageViewModel(AppState state)
    {
        _state = state;
        Title = state.Settings.Get().Name;
        Refresh();
    }

    public string Title { get; }

    public IReadOnlyList<InfoRow> Rows
    {
        get => _rows;
        private set => Set(ref _rows, value);
    }

    private bool CanOpenClose => _state.Session?.Can(Permission.OpenCloseElection) == true;
    private bool CanViewLog => _state.Session?.Can(Permission.ViewLog) == true;

    /// <summary>Abrir e encerrar exigem as senhas dos dois masters (pedidas em diálogo).</summary>
    public bool ShowOpen => CanOpenClose && _electionState == ElectionState.Preparation;
    public bool ShowZeresima => CanViewLog && _electionState == ElectionState.Preparation;
    public bool ShowClose => CanOpenClose && _electionState == ElectionState.Open;
    public int ReleasedCount => _releasedCount;
    public bool ShowReconcileReleased => ShowClose && _releasedCount > 0;
    public string ReconcileSummary =>
        $"Há {_releasedCount} eleitor(es) como LIBERADO e {_votedCount} como VOTOU. " +
        $"Se os eleitores já votaram na urna mas o aviso não chegou ao PC, confira se o total ({_releasedCount + _votedCount}) " +
        "bate com o contador de votos selados exibido na tela da urna antes de confirmar. " +
        "Se algum eleitor liberado NÃO votou, cancele primeiro a liberação dele na tela Autorizar voto.";
    public bool ShowCountAction => CanOpenClose && (_electionState == ElectionState.Closed || _electionState == ElectionState.Counted);
    public bool HasCountResult => _countResult is not null;
    public bool IsAnnulled => _countResult?.IsAnnulledByBlankMajority == true;
    public string OutcomeTitle => _countResult?.OutcomeTitle ?? "";
    public string OutcomeReason => _countResult?.OutcomeReason ?? "";
    public string AuditSummary => _countResult is null
        ? ""
        : $"Votos na urna: {_countResult.TotalSealedVotes}  ·  Eleitores que votaram: {_countResult.TotalVotersMarkedVoted}  ·  " +
          $"Válidos: {_countResult.ValidVotes}  ·  Brancos: {_countResult.BlankVotes} ({_countResult.BlankValidPercent:0.0}%)  ·  Nulos: {_countResult.NullVotes}";

    public IReadOnlyList<SlateCountRow> SlateResults => _countResult is null
        ? Array.Empty<SlateCountRow>()
        : _countResult.Slates.Select(s => new SlateCountRow(s.Number, s.Name, s.Votes, $"{s.ValidPercent:0.0}%")).ToList();

    public string LegalText
    {
        get => _legalText;
        set => Set(ref _legalText, value ?? "");
    }

    public void Refresh()
    {
        ElectionSettings s = _state.Settings.Get();
        _electionState = s.State;
        if (CanViewLog)
            _countResult = _state.Counter.Get(_state.Session!);
        if (CanOpenClose && _electionState == ElectionState.Open)
        {
            var counts = _state.Desk.GetCounts(_state.Session!);
            _releasedCount = counts.Released;
            _votedCount = counts.Voted;
        }
        else
        {
            _releasedCount = 0;
            _votedCount = 0;
        }
        Rows = new List<InfoRow>
        {
            new("Situação da eleição", StateText(s.State)),
            new("Dígitos do número da chapa", s.BallotDigits.ToString()),
            new("Voto em branco", "Sempre permitido"),
            new("Inclusão de eleitor na hora", s.AllowOnSiteAdd ? "Permitida" : "Desativada"),
            new("Dados do aluno na aprovação do mesário", s.ShowVoterName ? "Sim" : "Não"),
        };
        Raise(nameof(ShowOpen));
        Raise(nameof(ShowZeresima));
        Raise(nameof(ShowClose));
        Raise(nameof(ReleasedCount));
        Raise(nameof(ShowReconcileReleased));
        Raise(nameof(ReconcileSummary));
        Raise(nameof(ShowCountAction));
        Raise(nameof(HasCountResult));
        Raise(nameof(IsAnnulled));
        Raise(nameof(OutcomeTitle));
        Raise(nameof(OutcomeReason));
        Raise(nameof(AuditSummary));
        Raise(nameof(SlateResults));
    }

    /// <summary>Abre a votação com as senhas dos dois masters. Erros sobem para o diálogo mostrar.</summary>
    public async Task<CeremonyResult> OpenElectionAsync(string passwordA, string passwordB)
    {
        var lifecycle = _state.Lifecycle;
        var session = _state.Session!;
        CeremonyResult result = await Task.Run(() => lifecycle.Open(session, passwordA, passwordB));
        Refresh();
        await SendConfigToUrnaAsync();
        return result;
    }

    /// <summary>Depois de abrir, reenvia a configuração final à urna conectada (as chapas não mudam mais).</summary>
    private async Task SendConfigToUrnaAsync()
    {
        try
        {
            ConfigSendResult? sent = await _state.TrySendConfigAsync();
            if (sent is { Accepted: false })
                Warn("Votação aberta, mas a urna não aceitou a configuração: " + sent.Describe());
        }
        catch (Exception ex)
        {
            Warn("Votação aberta, mas não foi possível enviar a configuração à urna: " + ex.Message);
        }
    }

    /// <summary>Encerra a votação com as senhas dos dois masters. Erros sobem para o diálogo mostrar.</summary>
    public async Task<CeremonyResult> CloseElectionAsync(string passwordA, string passwordB)
    {
        var lifecycle = _state.Lifecycle;
        var session = _state.Session!;
        CeremonyResult result = await Task.Run(() => lifecycle.Close(session, passwordA, passwordB));
        Refresh();
        return result;
    }

    /// <summary>Marca todos os eleitores atualmente LIBERADO como VOTOU, com confirmação dos dois masters.</summary>
    public async Task<CeremonyResult> ReconcileReleasedAsync(string passwordA, string passwordB)
    {
        var desk = _state.Desk;
        var session = _state.Session!;
        (CeremonyResult ceremony, _) = await Task.Run(() => desk.CompleteAllReleasedManually(
            session, passwordA, passwordB,
            "Reconciliação de votos já gravados na urna cujo aviso de conclusão não chegou ao PC."));
        Refresh();
        return ceremony;
    }

    /// <summary>Coleta os votos selados da urna conectada e realiza a apuração com as senhas dos dois masters.</summary>
    public async Task<CeremonyResult> CountFromUrnaAsync(string passwordA, string passwordB)
    {
        IReadOnlyList<byte[]>? envelopes = await _state.Link.CollectVotesAsync();
        if (envelopes is null)
            throw new InvalidOperationException("A urna não está conectada ou não respondeu. Conecte a urna na aba Urna antes de apurar.");

        return await CountEnvelopesAsync(passwordA, passwordB, envelopes);
    }

    /// <summary>Realiza a apuração a partir de um arquivo de votos selados exportado da urna.</summary>
    public async Task<CeremonyResult> CountFromFileAsync(string path, string passwordA, string passwordB)
    {
        byte[] raw = await File.ReadAllBytesAsync(path);
        const int envSize = Urna.Core.Voting.SealedVote.EnvelopeLength;
        if (raw.Length % envSize != 0)
            throw new InvalidOperationException("O arquivo selecionado não é um pacote válido de votos selados (tamanho incompatível).");

        var envelopes = new List<byte[]>(raw.Length / envSize);
        for (int i = 0; i < raw.Length; i += envSize)
            envelopes.Add(raw.AsSpan(i, envSize).ToArray());

        return await CountEnvelopesAsync(passwordA, passwordB, envelopes);
    }

    private async Task<CeremonyResult> CountEnvelopesAsync(
        string passwordA, string passwordB, IReadOnlyList<byte[]> envelopes)
    {
        var counter = _state.Counter;
        var session = _state.Session!;
        (CeremonyResult ceremony, _) = await Task.Run(() => counter.Count(session, passwordA, passwordB, envelopes));
        Refresh();
        return ceremony;
    }

    public void SaveZeresima(string path)
    {
        try
        {
            string html = _state.Counter.BuildZeresimaHtml(_state.Session!);
            File.WriteAllText(path, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Succeed("Zerésima salva. Abra no navegador para imprimir ou salvar como PDF.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void SaveFinalReport(string path)
    {
        if (_countResult is null)
            return;

        try
        {
            string html = _state.Counter.BuildFinalReportHtml(_countResult, LegalText);
            File.WriteAllText(path, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Succeed("Ata e Boletim de Urna salvos. Abra no navegador para imprimir ou salvar como PDF.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    private static string StateText(ElectionState state) => state switch
    {
        ElectionState.Preparation => "Em preparação",
        ElectionState.Open => "Votação aberta",
        ElectionState.Closed => "Votação encerrada",
        ElectionState.Counted => "Apurada",
        _ => state.ToString(),
    };
}
