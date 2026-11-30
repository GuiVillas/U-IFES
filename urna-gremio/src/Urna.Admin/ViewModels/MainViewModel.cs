using System.Collections.ObjectModel;
using System.Windows.Input;
using Urna.Admin.Infrastructure;
using Urna.Core.Security;

namespace Urna.Admin.ViewModels;

public sealed class NavItem
{
    public NavItem(string title, Func<ScreenViewModel> create)
    {
        Title = title;
        Create = create;
    }

    public string Title { get; }
    public Func<ScreenViewModel> Create { get; }
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly ShellViewModel _shell;
    private NavItem? _selected;
    private ScreenViewModel? _page;

    public MainViewModel(ShellViewModel shell)
    {
        _shell = shell;
        Session session = shell.State.Session ?? throw new InvalidOperationException("Sem sessão.");
        UserText = $"{session.Name} · {RoleText(session.Role)}";
        ElectionName = shell.State.Settings.Get().Name;

        NavItems = new ObservableCollection<NavItem>();
        NavItems.Add(new NavItem("Início", () => new HomePageViewModel(shell.State)));

        if (session.Can(Permission.ManageUsers))
            NavItems.Add(new NavItem("Usuários", () => new UsersPageViewModel(shell.State)));
        if (session.Can(Permission.ManageSlates))
            NavItems.Add(new NavItem("Chapas", () => new SlatesPageViewModel(shell.State)));
        if (session.Can(Permission.ManageVoters))
            NavItems.Add(new NavItem("Eleitores", () => new VotersPageViewModel(shell.State)));
        if (session.Can(Permission.ConfigureElection))
            NavItems.Add(new NavItem("Urna", () => new UrnaPageViewModel(shell.State)));
        if (session.Can(Permission.ConfigureElection))
            NavItems.Add(new NavItem("Configurações", () => new SettingsPageViewModel(shell.State)));
        if (session.Can(Permission.ViewLog))
            NavItems.Add(new NavItem("Registro", () => new LogPageViewModel(shell.State)));
        if (session.Can(Permission.AuthorizeVoter))
            NavItems.Add(new NavItem("Autorizar voto", () => new DeskPageViewModel(shell.State)));

        LogoutCommand = new RelayCommand(() => _shell.Logout());
        LockCommand = new RelayCommand(() => _shell.Lock());
        ChangePasswordCommand = new RelayCommand(ShowChangePassword);
        Selected = NavItems[0];
    }

    public void Dispose()
    {
        if (_page is IDisposable disposable)
            disposable.Dispose();
    }

    public string UserText { get; }
    public string ElectionName { get; }
    public ObservableCollection<NavItem> NavItems { get; }
    public ICommand LogoutCommand { get; }
    public ICommand LockCommand { get; }
    public ICommand ChangePasswordCommand { get; }

    /// <summary>Masters não trocam a senha por aqui (ela é parte da chave do banco).</summary>
    public bool CanChangePassword => _shell.State.Session?.Role != Role.Master;
    public bool CanLock => _shell.State.Session?.Role == Role.Master;

    public NavItem? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value) && value is not null)
                Page = value.Create();
        }
    }

    public ScreenViewModel? Page
    {
        get => _page;
        private set
        {
            ScreenViewModel? old = _page;
            if (Set(ref _page, value) && old is IDisposable disposable)
                disposable.Dispose();
        }
    }

    private void ShowChangePassword()
    {
        Selected = null;
        Page = new ChangePasswordViewModel(_shell.State);
    }

    private static NavItem Placeholder(string title, string message) =>
        new(title, () => new PlaceholderPageViewModel(title, message));

    private static string RoleText(Role role) => role switch
    {
        Role.Master => "Master",
        Role.Mesario => "Mesário",
        Role.Auditor => "Auditor",
        _ => role.ToString(),
    };
}
