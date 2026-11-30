using Urna.Admin.Infrastructure;
using Urna.Core.Users;

namespace Urna.Admin.ViewModels;

public sealed class ChangePasswordViewModel : ScreenViewModel
{
    private readonly AppState _state;

    public ChangePasswordViewModel(AppState state)
    {
        _state = state;
    }

    public async Task ChangeAsync(string current, string newPassword, string confirm)
    {
        Error = null;
        Info = null;
        if (current.Length == 0) { Warn("Informe a senha atual."); return; }
        if (newPassword != confirm) { Warn("A confirmação da nova senha não confere."); return; }

        IsBusy = true;
        try
        {
            var session = _state.Session!;
            var users = _state.Users;
            await Task.Run(() => users.ChangeOwnPassword(session, current, newPassword));
            Succeed("Senha alterada.");
        }
        catch (AccountLockedException ex)
        {
            Fail("Muitas tentativas erradas. Tente novamente após " + ex.LockedUntil.ToLocalTime().ToString("HH:mm:ss") + ".");
        }
        catch (AuthenticationFailedException)
        {
            Fail("A senha atual está incorreta.");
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
