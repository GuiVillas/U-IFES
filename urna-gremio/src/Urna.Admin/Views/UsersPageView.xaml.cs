using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class UsersPageView : UserControl
{
    public UsersPageView()
    {
        InitializeComponent();
    }

    private UsersPageViewModel? Vm => DataContext as UsersPageViewModel;

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await vm.CreateAsync(NewPw.Password, NewConfirm.Password);
        if (!vm.HasError)
        {
            NewPw.Clear();
            NewConfirm.Clear();
        }
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not UserItem item) return;

        bool activate = !item.Active;
        if (!activate)
        {
            if (!ConfirmDialog.Ask(Window.GetWindow(this), "Desativar usuário",
                $"Desativar \"{item.Name}\" ({item.Login})? Essa pessoa não conseguirá mais entrar no sistema.", "Desativar"))
                return;
        }

        vm.SetActive(item, activate);
    }

    private void OnBeginReset(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not UserItem item) return;
        ResetPw.Clear();
        ResetConfirm.Clear();
        vm.BeginReset(item);
        ResetPw.Focus();
    }

    private void OnCancelReset(object sender, RoutedEventArgs e)
    {
        Vm?.CancelReset();
        ResetPw.Clear();
        ResetConfirm.Clear();
    }

    private async void OnConfirmReset(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await vm.ConfirmResetAsync(ResetPw.Password, ResetConfirm.Password);
        if (!vm.HasError)
        {
            ResetPw.Clear();
            ResetConfirm.Clear();
        }
    }
}
