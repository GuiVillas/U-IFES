using System.Windows;
using System.Windows.Controls;

namespace Urna.Admin.Views;

/// <summary>Confirmação que exige digitar um texto (ex.: o número da chapa) antes de liberar o botão.</summary>
public partial class TypeToConfirmDialog : DialogWindow
{
    private readonly string _expected;

    public TypeToConfirmDialog(string title, string message, string expected, string confirmText)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        _expected = expected;
        Loaded += (_, _) => TypedBox.Focus();
    }

    public string? Typed { get; private set; }

    private void OnTextChanged(object sender, TextChangedEventArgs e) =>
        ConfirmButton.IsEnabled = TypedBox.Text.Trim() == _expected;

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        Typed = TypedBox.Text;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
