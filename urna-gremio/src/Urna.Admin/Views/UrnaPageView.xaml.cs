using System.Windows;
using System.Windows.Controls;
using Urna.Admin.Infrastructure;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class UrnaPageView : UserControl
{
    public UrnaPageView()
    {
        InitializeComponent();
    }

    private UrnaPageViewModel? Vm => DataContext as UrnaPageViewModel;

    private void OnCopyCode(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || string.IsNullOrEmpty(vm.CodeText))
            return;

        try
        {
            Clipboard.SetText(vm.CodeText);
            ToastService.Show(ToastKind.Success, "Código copiado.");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ToastService.Show(ToastKind.Warning, "Não foi possível copiar. Selecione o texto e use Ctrl+C.");
        }
    }

    private void OnRegenerate(object sender, RoutedEventArgs e)
    {
        if (ConfirmDialog.Ask(Window.GetWindow(this), "Gerar nova chave",
                "Gerar uma nova chave de pareamento? A chave atual deixa de valer e a urna precisará ser pareada de novo.",
                "Gerar nova chave"))
            Vm?.Regenerate();
    }

    private void OnGenerateKey(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        bool redo = vm.HasKey;
        MastersConfirmDialog.Run(Window.GetWindow(this),
            redo ? "Refazer chave da eleição" : "Gerar chave da eleição",
            (redo ? "A chave atual será substituída e a urna precisará receber a nova. " : "") +
            "Os dois masters precisam digitar a sua senha. A parte secreta ficará protegida pelas duas senhas juntas.",
            redo ? "Refazer chave" : "Gerar chave",
            "Chave da eleição gerada.", danger: redo, vm.GenerateKeyAsync);
    }

    private async void OnSendConfig(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.SendConfigAsync();
    }

    private async void OnStartSimulator(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
            return;

        await vm.StartSimulatorAsync();
        OnOpenSimulator(sender, e);
    }

    private void OnOpenSimulator(object sender, RoutedEventArgs e)
    {
        if (Vm?.Simulator is not { } simulator || Window.GetWindow(this) is not { } owner)
            return;

        new SimulatorWindow(simulator) { Owner = owner }.Show();
    }

    private void OnStopSimulator(object sender, RoutedEventArgs e) => Vm?.StopSimulator();

    private async void OnConnectUsb(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.ConnectUsbAsync();
    }

    private void OnDisconnectUsb(object sender, RoutedEventArgs e) => Vm?.DisconnectUsb();
}
