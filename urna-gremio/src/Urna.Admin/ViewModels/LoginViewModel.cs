using Urna.Core.Users;

namespace Urna.Admin.ViewModels;

public sealed class LoginViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public LoginViewModel(ShellViewModel shell, string? info)
    {
        _shell = shell;
        if (!string.IsNullOrEmpty(info))
            Notice(info, 12);
        ElectionName = shell.State.Settings.Get().Name;
    }

    public string ElectionName { get; }
    public string Login { get; set; } = "";

    public async Task LoginAsync(string password)
    {
        Error = null;
        if (string.IsNullOrWhiteSpace(Login) || password.Length == 0)
        {
            Warn("Informe login e senha.");
            return;
        }

        IsBusy = true;
        try
        {
            string login = Login;
            var users = _shell.State.Users;
            var session = await Task.Run(() => users.Login(login, password));
            _shell.State.SignIn(session);
            _shell.ShowMain();
        }
        catch (AccountLockedException ex)
        {
            Fail("Usuário bloqueado temporariamente por excesso de tentativas. Tente novamente após " +
                    ex.LockedUntil.ToLocalTime().ToString("HH:mm:ss") + ".");
        }
        catch (AuthenticationFailedException)
        {
            Fail("Login ou senha incorretos.");
        }
        catch (Exception ex)
        {
            Fail("Não foi possível entrar: " + Describe(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Lock() => _shell.Lock();
}
