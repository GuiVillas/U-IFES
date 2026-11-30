using Urna.Admin.Infrastructure;
using Urna.Core.Storage;

namespace Urna.Admin.ViewModels;

public sealed class SetupViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public SetupViewModel(ShellViewModel shell)
    {
        _shell = shell;
    }

    public string DataDirectory => _shell.Options.DataDirectory;
    public string ElectionName { get; set; } = "";
    public string Master1Name { get; set; } = "";
    public string Master1Login { get; set; } = "";
    public string Master2Name { get; set; } = "";
    public string Master2Login { get; set; } = "";

    public async Task CreateAsync(string pw1, string confirm1, string pw2, string confirm2)
    {
        Error = null;

        if (string.IsNullOrWhiteSpace(ElectionName)) { Warn("Informe o nome da eleição."); return; }
        if (string.IsNullOrWhiteSpace(Master1Name) || string.IsNullOrWhiteSpace(Master1Login))
        { Warn("Preencha nome e login do Master 1."); return; }
        if (string.IsNullOrWhiteSpace(Master2Name) || string.IsNullOrWhiteSpace(Master2Login))
        { Warn("Preencha nome e login do Master 2."); return; }
        if (pw1.Length < ElectionVault.MinPasswordLength || pw2.Length < ElectionVault.MinPasswordLength)
        { Warn($"As senhas precisam ter pelo menos {ElectionVault.MinPasswordLength} caracteres."); return; }
        if (pw1 != confirm1) { Warn("A confirmação da senha do Master 1 não confere."); return; }
        if (pw2 != confirm2) { Warn("A confirmação da senha do Master 2 não confere."); return; }
        if (pw1 == pw2) { Warn("Os dois masters precisam ter senhas diferentes."); return; }
        if (string.Equals(Master1Login.Trim(), Master2Login.Trim(), StringComparison.OrdinalIgnoreCase))
        { Warn("Os dois masters precisam ter logins diferentes."); return; }

        IsBusy = true;
        try
        {
            string dir = _shell.Options.DataDirectory;
            string name = ElectionName, n1 = Master1Name, l1 = Master1Login, n2 = Master2Name, l2 = Master2Login;

            Directory.CreateDirectory(dir);
            DataLocation.TryRestrictAccess(dir);

            // O cofre recém-criado já fica aberto e vai para o estado do aplicativo
            // (a tela de login precisa dele para ler o nome da eleição e validar os logins).
            ElectionVault vault = await Task.Run(() => ElectionVault.Create(
                dir, name, new MasterSetup(n1, l1, pw1), new MasterSetup(n2, l2, pw2)));
            _shell.State.Attach(vault);

            _shell.ShowLogin("Eleição criada. Guarde o arquivo eleicao.meta e as duas senhas: sem eles os dados não podem ser recuperados. Entre com o login de um master.");
        }
        catch (ArgumentException ex)
        {
            Warn(ex.Message);
        }
        catch (Exception ex)
        {
            Fail("Não foi possível criar a eleição: " + Describe(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
