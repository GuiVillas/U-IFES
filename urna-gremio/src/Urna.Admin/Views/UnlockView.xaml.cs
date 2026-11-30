using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class UnlockView : UserControl
{
    public UnlockView()
    {
        InitializeComponent();
        Loaded += (_, _) => PwA.Focus();
    }

    private async void OnUnlock(object sender, RoutedEventArgs e)
    {
        if (DataContext is not UnlockViewModel vm)
            return;

        await vm.UnlockAsync(PwA.Password, PwB.Password);

        if (vm.HasError)
        {
            PwA.Clear();
            PwB.Clear();
            PwA.Focus();
        }
    }
}
