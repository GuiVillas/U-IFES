using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Urna.Admin.Infrastructure;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class LogPageView : UserControl
{
    public LogPageView()
    {
        InitializeComponent();
    }

    private LogPageViewModel? Vm => DataContext as LogPageViewModel;

    private async void OnVerify(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.VerifyAsync();
    }

    private void OnLoadMore(object sender, RoutedEventArgs e) => Vm?.LoadMore();

    private void OnCopyHead(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || string.IsNullOrEmpty(vm.HeadHash))
            return;

        try
        {
            Clipboard.SetText(vm.HeadHash);
            ToastService.Show(ToastKind.Success, "Hash copiado.");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            ToastService.Show(ToastKind.Warning, "Não foi possível copiar. Selecione o texto e use Ctrl+C.");
        }
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Salvar registro (log de auditoria)",
            FileName = "registro-eleicao.csv",
            Filter = "Planilha CSV|*.csv",
        };

        if (dialog.ShowDialog() == true)
            Vm?.ExportCsv(dialog.FileName);
    }
}
