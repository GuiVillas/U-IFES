using System.Windows;
using System.Windows.Media;
using Urna.Core.Elections;
using Urna.Core.Users;

namespace Urna.Admin.Views;

/// <summary>
/// Pede as senhas dos DOIS masters (em qualquer ordem), executa a ação e mostra o hash do log para a ata.
/// Erros aparecem no próprio diálogo; ele só fecha sozinho quando o usuário clica em Fechar ou Cancelar.
/// </summary>
public partial class MastersConfirmDialog : DialogWindow
{
    private readonly Func<string, string, Task<CeremonyResult>> _action;
    private readonly string _doneText;

    public MastersConfirmDialog(
        string title, string message, string confirmText, string doneText, bool danger,
        Func<string, string, Task<CeremonyResult>> action)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        ConfirmButton.Style = (Style)FindResource(danger ? "DangerButton" : "PrimaryButton");
        _doneText = doneText;
        _action = action;
        Loaded += (_, _) => PasswordA.Focus();
    }

    /// <summary>Mostra o diálogo. Devolve <c>true</c> se a ação foi concluída.</summary>
    public static bool Run(
        Window? owner, string title, string message, string confirmText, string doneText, bool danger,
        Func<string, string, Task<CeremonyResult>> action)
    {
        var dialog = new MastersConfirmDialog(title, message, confirmText, doneText, danger, action) { Owner = owner };
        dialog.ShowDialog();
        return dialog._succeeded;
    }

    private bool _succeeded;

    private async void OnConfirm(object sender, RoutedEventArgs e)
    {
        ErrorBox.Visibility = Visibility.Collapsed;
        if (PasswordA.Password.Length == 0 || PasswordB.Password.Length == 0)
        {
            ShowError("Digite as senhas dos dois masters.");
            return;
        }

        SetBusy(true);
        try
        {
            CeremonyResult result = await _action(PasswordA.Password, PasswordB.Password);
            _succeeded = true;
            PasswordA.Clear();
            PasswordB.Clear();
            DoneText.Text = $"{_doneText} Confirmada por {result.FirstMaster} e {result.SecondMaster}.";
            HashBox.Text = result.HeadHash;
            AskPanel.Visibility = Visibility.Collapsed;
            DonePanel.Visibility = Visibility.Visible;
        }
        catch (AccountLockedException ex)
        {
            ShowError("Muitas tentativas erradas. Tente novamente após " +
                      ex.LockedUntil.ToLocalTime().ToString("HH:mm:ss") + ".");
        }
        catch (AuthenticationFailedException)
        {
            ShowError("As senhas não conferem. É preciso a senha de cada um dos dois masters.");
        }
        catch (Exception ex) when (ex is AccessDeniedException or InvalidOperationException)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            ShowError("Erro inesperado: " + ex.Message + " [" + ex.GetType().Name + "]");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        ConfirmButton.IsEnabled = !busy;
        PasswordA.IsEnabled = !busy;
        PasswordB.IsEnabled = !busy;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Foreground = (Brush)FindResource("DangerBrush");
        ErrorBox.Visibility = Visibility.Visible;
        PasswordA.Clear();
        PasswordB.Clear();
        PasswordA.Focus();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = _succeeded;

    private void OnClose(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(HashBox.Text); }
        catch (System.Runtime.InteropServices.COMException) { /* área de transferência ocupada */ }
    }
}
