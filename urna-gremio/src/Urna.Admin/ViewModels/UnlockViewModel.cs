using Urna.Admin.Infrastructure;
using Urna.Core;
using Urna.Core.Storage;

namespace Urna.Admin.ViewModels;

public sealed class UnlockViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public UnlockViewModel(ShellViewModel shell)
    {
        _shell = shell;
    }

    public async Task UnlockAsync(string passwordA, string passwordB)
    {
        Error = null;
        if (passwordA.Length == 0 || passwordB.Length == 0)
        {
            Warn("Digite as senhas dos dois masters.");
            return;
        }

        IsBusy = true;
        try
        {
            string dir = _shell.Options.DataDirectory;
            ElectionVault vault = await Task.Run(() => ElectionVault.OpenAnyOrder(dir, passwordA, passwordB));
            _shell.State.Attach(vault);
            _shell.ShowLogin();
        }
        catch (InvalidCredentialsException)
        {
            Fail("Senhas incorretas. É preciso informar as senhas corretas dos dois masters.");
        }
        catch (FileNotFoundException ex)
        {
            Fail("Arquivo da eleição não encontrado: " + Path.GetFileName(ex.FileName));
        }
        catch (InvalidDataException)
        {
            Fail("O arquivo eleicao.meta está danificado. Restaure-o a partir do backup.");
        }
        catch (Exception ex)
        {
            Fail("Não foi possível abrir a eleição: " + Describe(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
