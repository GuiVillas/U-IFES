using System.Windows;
using System.Windows.Media;

namespace Urna.Admin.Views;

/// <summary>Confirmação no estilo do sistema. Enter e Esc cancelam: confirmar exige clicar no botão.</summary>
public partial class ConfirmDialog : DialogWindow
{
    public ConfirmDialog(string title, string message, string confirmText, bool danger)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        IconBox.Background = (Brush)FindResource(danger ? "DangerBrush" : "AccentBrush");
        ConfirmButton.Style = (Style)FindResource(danger ? "DangerButton" : "PrimaryButton");
    }

    /// <summary>Mostra a confirmação e devolve <c>true</c> se o usuário confirmou.</summary>
    public static bool Ask(Window? owner, string title, string message, string confirmText, bool danger = true)
    {
        var dialog = new ConfirmDialog(title, message, confirmText, danger) { Owner = owner };
        return dialog.ShowDialog() == true;
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
