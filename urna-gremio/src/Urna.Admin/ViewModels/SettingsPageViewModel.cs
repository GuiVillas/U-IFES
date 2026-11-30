using Urna.Admin.Infrastructure;
using Urna.Core.Elections;

namespace Urna.Admin.ViewModels;

public sealed class SettingsPageViewModel : ScreenViewModel
{
    private readonly AppState _state;
    private string _digits = "";
    private bool _allowOnSite;
    private bool _showName;
    private bool _isEditable;
    private bool _digitsEditable;
    private bool _hasSlates;
    private string _stateText = "";
    private ElectionSettings _loaded = null!;

    public SettingsPageViewModel(AppState state)
    {
        _state = state;
        Load();
    }

    public string ElectionName { get; private set; } = "";
    public string StateText { get => _stateText; private set => Set(ref _stateText, value); }
    public string Digits { get => _digits; set => Set(ref _digits, value); }
    public bool AllowOnSite { get => _allowOnSite; set => Set(ref _allowOnSite, value); }
    public bool ShowName { get => _showName; set => Set(ref _showName, value); }
    public bool IsEditable { get => _isEditable; private set { if (Set(ref _isEditable, value)) Raise(nameof(IsLocked)); } }
    public bool IsLocked => !_isEditable;
    public bool DigitsEditable { get => _digitsEditable; private set => Set(ref _digitsEditable, value); }
    public bool HasSlates { get => _hasSlates; private set => Set(ref _hasSlates, value); }

    private void Load()
    {
        _loaded = _state.Settings.Get();
        ElectionName = _loaded.Name;
        Raise(nameof(ElectionName));
        StateText = _loaded.State switch
        {
            ElectionState.Preparation => "Em preparação",
            ElectionState.Open => "Votação aberta",
            ElectionState.Closed => "Votação encerrada",
            ElectionState.Counted => "Apurada",
            _ => _loaded.State.ToString(),
        };
        IsEditable = _loaded.State == ElectionState.Preparation;
        HasSlates = _state.Slates.List(_state.Session!).Count > 0;
        DigitsEditable = IsEditable && !HasSlates;
        Digits = _loaded.BallotDigits.ToString();
        AllowOnSite = _loaded.AllowOnSiteAdd;
        ShowName = _loaded.ShowVoterName;
    }

    public void Discard()
    {
        Error = null;
        Info = null;
        Load();
    }

    public void Save()
    {
        Error = null;
        Info = null;

        if (!int.TryParse(Digits.Trim(), out int digits)
            || digits < ElectionSettingsService.MinBallotDigits || digits > ElectionSettingsService.MaxBallotDigits)
        {
            Warn($"Os dígitos do número da chapa devem ser um número de {ElectionSettingsService.MinBallotDigits} a {ElectionSettingsService.MaxBallotDigits}.");
            return;
        }

        try
        {
            var session = _state.Session!;
            var settings = _state.Settings;
            int changes = 0;

            if (digits != _loaded.BallotDigits) { settings.SetBallotDigits(session, digits); changes++; }
            if (AllowOnSite != _loaded.AllowOnSiteAdd) { settings.SetAllowOnSiteAdd(session, AllowOnSite); changes++; }
            if (ShowName != _loaded.ShowVoterName) { settings.SetShowVoterName(session, ShowName); changes++; }

            Load();
            if (changes == 0)
                Notice("Nenhuma alteração para salvar.");
            else
                Succeed("Configurações salvas.");
        }
        catch (Exception ex)
        {
            string message = Friendly(ex);
            Load();
            Fail(message);
        }
    }
}
