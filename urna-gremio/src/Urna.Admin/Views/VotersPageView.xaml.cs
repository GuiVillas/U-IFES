using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class VotersPageView : UserControl
{
    public VotersPageView()
    {
        InitializeComponent();
    }

    private VotersPageViewModel? Vm => DataContext as VotersPageViewModel;

    private static VoterItem? Item(object sender) => (sender as FrameworkElement)?.DataContext as VoterItem;

    private void OnNew(object sender, RoutedEventArgs e) => Vm?.BeginNew();

    private void OnAddOnSite(object sender, RoutedEventArgs e) => Vm?.BeginOnSite();

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Item(sender) is { } item)
            vm.BeginEdit(item);
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Item(sender) is { } item)
            vm.ToggleEligible(item);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Item(sender) is not { } item)
            return;

        if (ConfirmDialog.Ask(Window.GetWindow(this), "Remover eleitor",
                $"Remover o eleitor {item.Registration} ({item.DisplayName}) da lista?", "Remover"))
            vm.Delete(item);
    }

    private void OnSave(object sender, RoutedEventArgs e) => Vm?.Save();

    private void OnCancelForm(object sender, RoutedEventArgs e) => Vm?.CancelForm();

    private void OnLoadMore(object sender, RoutedEventArgs e) => Vm?.LoadMore();

    private void OnImportCsv(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolher planilha de eleitores (CSV)",
            Filter = "Planilhas CSV|*.csv;*.txt|Todos os arquivos|*.*",
        };

        if (dialog.ShowDialog() == true)
            Vm?.BeginImport(dialog.FileName);
    }

    private void OnConfirmImport(object sender, RoutedEventArgs e) => Vm?.ConfirmImport();

    private void OnCancelImport(object sender, RoutedEventArgs e) => Vm?.CancelImport();

    private void OnExportProblems(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Salvar problemas da importação",
            FileName = "problemas-importacao.csv",
            Filter = "Planilha CSV|*.csv",
        };

        if (dialog.ShowDialog() == true)
            Vm?.ExportProblems(dialog.FileName);
    }
}
