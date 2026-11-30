using System.Windows;
using Urna.Admin.Infrastructure;
using Urna.Admin.ViewModels;

namespace Urna.Admin;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            ToastService.Show(ToastKind.Error, "Ocorreu um erro inesperado: " + args.Exception.Message, 15);
            args.Handled = true;
        };

        var options = StartupOptions.Parse(e.Args);
        var state = new AppState();
        var shell = new ShellViewModel(state, options);

        var window = new MainWindow { DataContext = shell };
        MainWindow = window;
        window.Show();

        shell.Start();
    }
}
