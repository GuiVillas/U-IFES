using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class HomePageView : UserControl
{
    public HomePageView()
    {
        InitializeComponent();
    }

    private HomePageViewModel? Vm => DataContext as HomePageViewModel;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        MastersConfirmDialog.Run(Window.GetWindow(this), "Abrir votação",
            "Abrir a votação agora? Chapas, eleitores e configurações ficarão travados e não poderão mais ser alterados. " +
            "Os dois masters precisam digitar a sua senha.",
            "Abrir votação", "Votação aberta. Cadastros e configurações estão travados.", danger: false,
            vm.OpenElectionAsync);
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        MastersConfirmDialog.Run(Window.GetWindow(this), "Encerrar votação",
            "Encerrar a votação agora? A mesa não poderá mais liberar eleitores. " +
            "Os dois masters precisam digitar a sua senha.",
            "Encerrar votação", "Votação encerrada.", danger: true,
            vm.CloseElectionAsync);
    }

    private void OnReconcileReleased(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        int count = vm.ReleasedCount;
        MastersConfirmDialog.Run(Window.GetWindow(this), "Confirmar liberados como VOTOU",
            $"Marcar todos os {count} eleitor(es) atualmente como LIBERADO para VOTOU? " +
            "Confirme antes na tela da urna se o total de votos selados confere. " +
            "Esta ação exige as senhas dos dois masters e fica registrada no log de auditoria.",
            "Confirmar como VOTOU", "Eleitores liberados marcados como VOTOU. Agora já é possível encerrar a votação.",
            danger: false, vm.ReconcileReleasedAsync);
    }

    private void OnCountFromUrna(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        MastersConfirmDialog.Run(Window.GetWindow(this), "Apurar votos da urna",
            "Os votos selados serão coletados da urna conectada e abertos com a chave privada da eleição. " +
            "Os dois masters precisam digitar a sua senha.",
            "Apurar eleição", "Apuração concluída.", danger: false,
            vm.CountFromUrnaAsync);
    }

    private void OnCountFromFile(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var open = new OpenFileDialog
        {
            Title = "Escolher arquivo de votos selados exportado da urna",
            Filter = "Votos selados (*.urna;*.bin)|*.urna;*.bin|Todos os arquivos|*.*",
        };
        if (open.ShowDialog() != true)
            return;

        string path = open.FileName;
        MastersConfirmDialog.Run(Window.GetWindow(this), "Apurar votos de arquivo",
            "Os votos selados do arquivo selecionado serão abertos com a chave privada da eleição. " +
            "Os dois masters precisam digitar a sua senha.",
            "Apurar eleição", "Apuração concluída.", danger: false,
            (pwA, pwB) => vm.CountFromFileAsync(path, pwA, pwB));
    }

    private void OnSaveZeresima(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var save = new SaveFileDialog
        {
            Title = "Salvar Zerésima da Eleição",
            FileName = "zeresima-eleicao.html",
            Filter = "Documento HTML (imprimível em PDF)|*.html",
        };
        if (save.ShowDialog() == true)
            vm.SaveZeresima(save.FileName);
    }

    private void OnSaveFinalReport(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var save = new SaveFileDialog
        {
            Title = "Salvar Ata e Boletim de Urna",
            FileName = "ata-boletim-urna.html",
            Filter = "Documento HTML (imprimível em PDF)|*.html",
        };
        if (save.ShowDialog() == true)
            vm.SaveFinalReport(save.FileName);
    }
}
