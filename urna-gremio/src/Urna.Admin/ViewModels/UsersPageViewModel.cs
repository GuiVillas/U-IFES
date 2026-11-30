using System.Collections.ObjectModel;
using System.Globalization;
using Urna.Admin.Infrastructure;
using Urna.Core.Security;
using Urna.Core.Users;

namespace Urna.Admin.ViewModels;

/// <summary>Uma linha da lista de usuários.</summary>
public sealed class UserItem
{
    public UserItem(UserInfo info)
    {
        Id = info.Id;
        Name = info.Name;
        Login = info.Login;
        Active = info.Active;
        IsMaster = info.Role == Role.Master;
        RoleText = info.Role switch
        {
            Role.Master => "Master",
            Role.Mesario => "Mesário",
            Role.Auditor => "Auditor",
            _ => info.Role.ToString(),
        };
        CreatedText = DateTimeOffset.TryParse(info.CreatedAt, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTimeOffset when)
            ? when.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : info.CreatedAt;
    }

    public long Id { get; }
    public string Name { get; }
    public string Login { get; }
    public bool Active { get; }
    public bool IsMaster { get; }
    public string RoleText { get; }
    public string CreatedText { get; }
    public string StatusText => Active ? "Ativo" : "Desativado";
    public string ToggleText => Active ? "Desativar" : "Reativar";
    public bool CanManage => !IsMaster;
}

public sealed class UsersPageViewModel : ScreenViewModel
{
    private readonly AppState _state;
    private string _newName = "";
    private string _newLogin = "";
    private bool _newIsMesario = true;
    private UserItem? _resetTarget;
    private readonly List<UserItem> _all = new();
    private string _searchText = "";

    public UsersPageViewModel(AppState state)
    {
        _state = state;
        Users = new ObservableCollection<UserItem>();
        Refresh();
    }

    public ObservableCollection<UserItem> Users { get; }

    public string NewName { get => _newName; set => Set(ref _newName, value); }
    public string NewLogin { get => _newLogin; set => Set(ref _newLogin, value); }

    public bool NewIsMesario
    {
        get => _newIsMesario;
        set { if (Set(ref _newIsMesario, value)) Raise(nameof(NewIsAuditor)); }
    }

    public bool NewIsAuditor
    {
        get => !_newIsMesario;
        set => NewIsMesario = !value;
    }

    public UserItem? ResetTarget
    {
        get => _resetTarget;
        private set { if (Set(ref _resetTarget, value)) { Raise(nameof(IsResetting)); Raise(nameof(ResetTitle)); } }
    }

    public bool IsResetting => _resetTarget is not null;
    public string ResetTitle => _resetTarget is null ? "" : $"Nova senha para {_resetTarget.Name} ({_resetTarget.Login})";

    public bool HasAny => _all.Count > 0;
    public bool IsEmpty => Users.Count == 0;
    public string EmptyText => "Nenhum usuário encontrado para essa busca.";
    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value ?? "")) ApplyFilter(); }
    }

    public void Refresh()
    {
        _all.Clear();
        foreach (UserInfo info in _state.Users.ListUsers(_state.Session!))
            _all.Add(new UserItem(info));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Users.Clear();
        foreach (UserItem u in _all)
        {
            if (string.IsNullOrWhiteSpace(_searchText)
                || TextMatch.Contains(u.Name, _searchText) || TextMatch.Contains(u.Login, _searchText)
                || TextMatch.Contains(u.RoleText, _searchText) || TextMatch.Contains(u.StatusText, _searchText))
                Users.Add(u);
        }

        Raise(nameof(HasAny)); Raise(nameof(IsEmpty));
    }

    public async Task CreateAsync(string password, string confirm)
    {
        Error = null;
        Info = null;
        if (string.IsNullOrWhiteSpace(NewName)) { Warn("Informe o nome do usuário."); return; }
        if (string.IsNullOrWhiteSpace(NewLogin)) { Warn("Informe o login."); return; }
        if (password != confirm) { Warn("A confirmação da senha não confere."); return; }

        IsBusy = true;
        try
        {
            string name = NewName, login = NewLogin;
            Role role = NewIsMesario ? Role.Mesario : Role.Auditor;
            Session session = _state.Session!;
            UserService users = _state.Users;
            UserInfo created = await Task.Run(() => users.CreateUser(session, name, login, password, role));
            Refresh();
            NewName = "";
            NewLogin = "";
            Succeed($"Usuário \"{created.Login}\" criado.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetActive(UserItem item, bool active)
    {
        Error = null;
        Info = null;
        try
        {
            _state.Users.SetActive(_state.Session!, item.Id, active);
            Refresh();
            Succeed(active ? $"Usuário \"{item.Login}\" reativado." : $"Usuário \"{item.Login}\" desativado.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void BeginReset(UserItem item)
    {
        Error = null;
        Info = null;
        ResetTarget = item;
    }

    public void CancelReset() => ResetTarget = null;

    public async Task ConfirmResetAsync(string password, string confirm)
    {
        Error = null;
        Info = null;
        if (_resetTarget is null) return;
        if (password != confirm) { Warn("A confirmação da senha não confere."); return; }

        IsBusy = true;
        try
        {
            UserItem target = _resetTarget;
            Session session = _state.Session!;
            UserService users = _state.Users;
            await Task.Run(() => users.ResetPassword(session, target.Id, password));
            ResetTarget = null;
            Succeed($"Senha de \"{target.Login}\" redefinida.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
