using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class DeskPageView : UserControl
{
    public DeskPageView()
    {
        InitializeComponent();
    }

    private DeskPageViewModel? Vm => DataContext as DeskPageViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => FocusInput();

    private void FocusInput()
    {
        RegistrationBox.Focus();
        RegistrationBox.SelectAll();
    }

    private void OnRegistrationKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnLookup(sender, e);
        }
    }

    private void OnLookup(object sender, RoutedEventArgs e)
    {
        Vm?.Lookup();
        if (Vm is { IsReady: false })
            FocusInput();
    }

    private async void OnApprove(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.ApproveAsync();
        FocusInput();
    }

    private void OnBeginRefuse(object sender, RoutedEventArgs e) => Vm?.BeginRefuse();

    private void OnCancelRefuse(object sender, RoutedEventArgs e) => Vm?.CancelRefuse();

    private void OnConfirmRefuse(object sender, RoutedEventArgs e)
    {
        Vm?.ConfirmRefuse();
        if (Vm is { IsRefusing: false })
            FocusInput();
    }

    private async void OnCancelRelease(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.CancelReleaseAsync();
        FocusInput();
    }
}
