using Urna.Admin.Infrastructure;
using Urna.Core.Security;

namespace Urna.Admin.ViewModels;

/// <summary>Decide qual tela está ativa e cuida do logout por inatividade.</summary>
public sealed class ShellViewModel : ObservableObject
{
    private object? _current;
    private readonly IdleMonitor _idle;

    public ShellViewModel(AppState state, StartupOptions options)
    {
        State = state;
        Options = options;
        state.DevMode = options.Dev;
        _idle = new IdleMonitor(options.IdleTimeout);
        _idle.TimedOut += OnIdleTimeout;
    }

    public AppState State { get; }
    public StartupOptions Options { get; }

    public object? Current
    {
        get => _current;
        private set
        {
            object? old = _current;
            if (Set(ref _current, value) && old is IDisposable disposable)
                disposable.Dispose();
        }
    }

    public void Start()
    {
        switch (AppState.DetectStart(Options.DataDirectory))
        {
            case StartMode.NeedsSetup:
                Current = new SetupViewModel(this);
                break;
            case StartMode.NeedsUnlock:
                Current = new UnlockViewModel(this);
                break;
            default:
                Current = new ErrorViewModel(
                    "Pasta de dados incompleta",
                    "Existe só um dos dois arquivos da eleição (eleicao.db / eleicao.meta) em " +
                    Options.DataDirectory + ". Restaure o arquivo que falta a partir do backup. " +
                    "O sistema não cria uma eleição nova por cima para não perder dados.");
                break;
        }
    }

    public void ShowLogin(string? info = null)
    {
        _idle.Stop();
        ToastService.Clear();
        Current = new LoginViewModel(this, info);
    }

    public void ShowUnlock()
    {
        _idle.Stop();
        ToastService.Clear();
        Current = new UnlockViewModel(this);
    }

    public void ShowMain()
    {
        Current = new MainViewModel(this);
        Session? s = State.Session;
        if (s is not null && s.Role != Role.Mesario)
            _idle.Start();
    }

    /// <summary>Sair: volta ao login (o banco continua aberto).</summary>
    public void Logout(string? info = null)
    {
        State.SignOut();
        ShowLogin(info);
    }

    /// <summary>Bloquear: fecha o banco; reabrir exige as duas senhas de master.</summary>
    public void Lock()
    {
        State.Lock();
        ShowUnlock();
    }

    private void OnIdleTimeout() =>
        Logout("Sessão encerrada por inatividade. Entre novamente.");
}
