using System.Collections.ObjectModel;
using System.Globalization;
using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Voters;

namespace Urna.Admin.ViewModels;

/// <summary>Uma linha da lista de atendimentos recentes da mesa.</summary>
public sealed class DeskRow
{
    public DeskRow(DeskEvent e)
    {
        Label = e.Acao switch
        {
            "VOTO_APROVADO" => "Voto aprovado",
            "VOTO_RECUSADO" => "Voto recusado",
            "LIBERACAO_CANCELADA" => "Liberação cancelada",
            "LIBERACAO_FALHOU" => "Liberação falhou",
            "VOTO_CONCLUIDO" => "Voto concluído",
            "VOTOS_CONCLUIDOS_MANUAL" => "Votos concluídos (reconciliação)",
            _ => e.Acao,
        };
        Details = e.Detalhes;
        UserText = e.Usuario;
        TimeText = DateTimeOffset.TryParse(e.DataHora, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTimeOffset when)
            ? when.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : e.DataHora;
    }

    public string Label { get; }
    public string Details { get; }
    public string UserText { get; }
    public string TimeText { get; }
}

/// <summary>Tela "Autorizar voto": o mesário digita a matrícula, vê os dados e aprova ou recusa.</summary>
public sealed class DeskPageViewModel : ScreenViewModel, IDisposable
{
    private static readonly RefusalReason[] Reasons =
        { RefusalReason.NoDocument, RefusalReason.OtherStudent, RefusalReason.Other };

    private readonly AppState _state;
    private string _registration = "";
    private LookupResult? _result;
    private bool _isRefusing;
    private RefusalReason _reason = RefusalReason.NoDocument;
    private string _refuseNote = "";
    private string _cancelReason = "";
    private bool _isOpen;
    private VoterCounts _counts = new(0, 0, 0, 0, 0, 0);
    private bool _disposed;

    public DeskPageViewModel(AppState state)
    {
        _state = state;
        state.LinkActivity += OnActivity;
        Recent = new ObservableCollection<DeskRow>();
        ReasonOptions = new ObservableCollection<CategoryOption>(
            Reasons.Select(r => new CategoryOption(VotingDeskService.ReasonText(r), r == RefusalReason.NoDocument, OnReasonSelected)));
        RefreshSummary();
    }

    public ObservableCollection<DeskRow> Recent { get; }
    public ObservableCollection<CategoryOption> ReasonOptions { get; }

    public string Registration
    {
        get => _registration;
        set => Set(ref _registration, value ?? "");
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set { if (Set(ref _isOpen, value)) Raise(nameof(IsClosedBanner)); }
    }

    public bool IsClosedBanner => !_isOpen;

    // ---- urna ----
    public bool LinkReady => _state.Link.State == LinkState.Ready;
    public bool ShowLinkWarning => _isOpen && !LinkReady;
    public string LinkText => _state.Link.State switch
    {
        LinkState.Disconnected => "A urna não está conectada. Peça ao master para conferir a conexão (tela Urna).",
        LinkState.Connecting => "Conectando à urna…",
        LinkState.NotReady => "A urna está conectada, mas ainda não está pronta.",
        LinkState.Voting => "A urna está ocupada: há um eleitor votando. Aguarde ele terminar.",
        _ => "",
    };

    // ---- resultado da consulta ----
    public bool IsReady => _result is { IsReady: true };
    public bool HasProblem => _result is { IsReady: false };
    public string ProblemText => _result is { IsReady: false } r ? r.Message : "";
    public string VoterRegistration => _result?.Voter?.Registration ?? "";
    public string? VoterName => _result?.Voter?.Name;
    public bool HasName => !string.IsNullOrWhiteSpace(_result?.Voter?.Name);
    public string? VoterTurma => _result?.Voter?.Turma;
    public bool HasTurma => !string.IsNullOrWhiteSpace(_result?.Voter?.Turma);
    public bool IsOnSite => _result?.Voter?.Origin == VoterOrigin.OnSite;

    /// <summary>Master pode cancelar a liberação de quem foi liberado e não votou.</summary>
    public bool CanCancelRelease =>
        _result is { Outcome: DeskOutcome.AlreadyReleased } && _state.Session?.Can(Permission.ManageVoters) == true;

    public string CancelReason { get => _cancelReason; set => Set(ref _cancelReason, value ?? ""); }

    // ---- recusa ----
    public bool IsRefusing
    {
        get => _isRefusing;
        private set { if (Set(ref _isRefusing, value)) { Raise(nameof(IsNotRefusing)); Raise(nameof(NoteIsRequired)); } }
    }

    public bool IsNotRefusing => !_isRefusing;
    public bool NoteIsRequired => _reason == RefusalReason.Other;
    public string RefuseNote { get => _refuseNote; set => Set(ref _refuseNote, value ?? ""); }

    // ---- resumo ----
    public string CountsText =>
        $"Aptos: {_counts.Eligible}   ·   Liberados: {_counts.Released}   ·   Já votaram: {_counts.Voted}   ·   Inaptos: {_counts.Ineligible}";

    public bool HasRecent => Recent.Count > 0;

    private void OnReasonSelected(CategoryOption option)
    {
        _reason = Reasons.First(r => VotingDeskService.ReasonText(r) == option.Name);
        Raise(nameof(NoteIsRequired));
    }

    public void RefreshSummary()
    {
        try
        {
            IsOpen = _state.Settings.Get().State == ElectionState.Open;
            _counts = _state.Desk.GetCounts(_state.Session!);
            Recent.Clear();
            foreach (DeskEvent e in _state.Desk.Recent(_state.Session!, 20))
                Recent.Add(new DeskRow(e));
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }

        Raise(nameof(CountsText));
        Raise(nameof(HasRecent));
        Raise(nameof(LinkReady)); Raise(nameof(ShowLinkWarning)); Raise(nameof(LinkText));
    }

    public void Lookup()
    {
        Error = null;
        Info = null;
        Clear(keepRegistration: true);
        if (string.IsNullOrWhiteSpace(Registration))
        {
            Warn("Digite a matrícula do aluno.");
            return;
        }

        try
        {
            SetResult(_state.Desk.Lookup(_state.Session!, Registration));
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public async Task ApproveAsync()
    {
        if (IsBusy || _result?.Voter is not { } voter || !_result.IsReady)
            return;

        if (!LinkReady)
        {
            Warn("A urna não está pronta. Aguarde a conexão da urna.");
            return;
        }

        IsBusy = true;
        try
        {
            Release release;
            try
            {
                release = _state.Desk.Approve(_state.Session!, voter.Id);
            }
            catch (Exception ex)
            {
                Warn(Friendly(ex));
                Clear(keepRegistration: true);
                return;
            }

            AuthorizeResult result;
            try
            {
                result = await _state.Link.AuthorizeAsync(release.TicketId, VotingDeskService.TicketValidity);
            }
            catch (Exception)
            {
                result = new AuthorizeResult(false, AuthorizeRefusal.NoResponse);
            }

            if (result.Accepted)
            {
                Succeed($"Voto aprovado: matrícula {voter.Registration}. Chame o eleitor à urna.");
                Clear(keepRegistration: false);
            }
            else
            {
                try
                {
                    _state.Desk.AbortRelease(_state.Session!, release.TicketId, result.Describe());
                }
                catch (Exception ex)
                {
                    Fail(Friendly(ex));
                }

                Warn($"{result.Describe()} A aprovação foi desfeita; tente de novo.");
                Clear(keepRegistration: true);
            }
        }
        finally
        {
            IsBusy = false;
            RefreshSummary();
        }
    }

    public void BeginRefuse()
    {
        if (IsReady)
            IsRefusing = true;
    }

    public void CancelRefuse()
    {
        IsRefusing = false;
        RefuseNote = "";
    }

    public void ConfirmRefuse()
    {
        if (_result?.Voter is not { } voter || !_result.IsReady)
            return;

        try
        {
            _state.Desk.Refuse(_state.Session!, voter.Id, _reason, RefuseNote);
            Notice($"Voto recusado: matrícula {voter.Registration}. O motivo foi registrado.");
            Clear(keepRegistration: false);
        }
        catch (ArgumentException ex)
        {
            Warn(Friendly(ex));
            return;
        }
        catch (Exception ex)
        {
            Warn(Friendly(ex));
            Clear(keepRegistration: true);
        }

        RefreshSummary();
    }

    public async Task CancelReleaseAsync()
    {
        if (_result?.Voter is not { } voter || !CanCancelRelease)
            return;

        byte[]? ticket;
        try
        {
            ticket = _state.Desk.CancelRelease(_state.Session!, voter.Id, CancelReason);
        }
        catch (ArgumentException ex)
        {
            Warn(Friendly(ex));
            return;
        }
        catch (Exception ex)
        {
            Warn(Friendly(ex));
            RefreshSummary();
            return;
        }

        bool urnaNotified = true;
        if (ticket is not null && _state.Link.State != LinkState.Disconnected)
        {
            try
            {
                urnaNotified = await _state.Link.CancelAsync(ticket);
            }
            catch (Exception)
            {
                urnaNotified = false;
            }
        }

        Succeed(urnaNotified
            ? $"Liberação cancelada: matrícula {voter.Registration}. O eleitor voltou a apto."
            : $"Liberação cancelada: matrícula {voter.Registration}. A urna não confirmou o cancelamento; confira a urna.");
        Clear(keepRegistration: false);
        RefreshSummary();
    }

    public void Dispose()
    {
        _disposed = true;
        _state.LinkActivity -= OnActivity;
    }

    private void OnActivity()
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed)
                RefreshSummary();
        }));
    }

    private void SetResult(LookupResult result)
    {
        _result = result;
        RaiseResult();
    }

    private void Clear(bool keepRegistration)
    {
        _result = null;
        _isRefusing = false;
        _refuseNote = "";
        _cancelReason = "";
        if (!keepRegistration)
            _registration = "";
        foreach (CategoryOption o in ReasonOptions)
            o.IsSelected = o.Name == VotingDeskService.ReasonText(RefusalReason.NoDocument);
        _reason = RefusalReason.NoDocument;
        RaiseResult();
        Raise(nameof(IsRefusing)); Raise(nameof(IsNotRefusing)); Raise(nameof(RefuseNote)); Raise(nameof(CancelReason));
        Raise(nameof(Registration));
    }

    private void RaiseResult()
    {
        Raise(nameof(IsReady)); Raise(nameof(HasProblem)); Raise(nameof(ProblemText));
        Raise(nameof(VoterRegistration)); Raise(nameof(VoterName)); Raise(nameof(HasName));
        Raise(nameof(VoterTurma)); Raise(nameof(HasTurma)); Raise(nameof(IsOnSite));
        Raise(nameof(CanCancelRelease)); Raise(nameof(NoteIsRequired));
    }
}
