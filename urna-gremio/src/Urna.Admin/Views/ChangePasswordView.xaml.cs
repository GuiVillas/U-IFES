using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class ChangePasswordView : UserControl
{
    public ChangePasswordView()
    {
        InitializeComponent();
    }

    private async void OnChange(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ChangePasswordViewModel vm) return;
        await vm.ChangeAsync(Current.Password, NewPw.Password, Confirm.Password);
        Current.Clear();
        NewPw.Clear();
        Confirm.Clear();
    }
}
