using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SetupViewModel vm)
            return;

        await vm.CreateAsync(Pw1.Password, Confirm1.Password, Pw2.Password, Confirm2.Password);

        // Se a tela ainda está ativa (houve erro), limpa as senhas digitadas.
        if (vm.HasError)
        {
            Pw1.Clear();
            Confirm1.Clear();
            Pw2.Clear();
            Confirm2.Clear();
        }
    }
}
