using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
        Loaded += (_, _) => LoginBox.Focus();
    }

    private async void OnLogin(object sender, RoutedEventArgs e)
    {
        if (DataContext is not LoginViewModel vm)
            return;

        await vm.LoginAsync(Pw.Password);

        if (vm.HasError)
        {
            Pw.Clear();
            Pw.Focus();
        }
    }

    private void OnLock(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm)
            vm.Lock();
    }
}
