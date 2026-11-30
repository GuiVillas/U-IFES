using System.Windows;
using System.Windows.Controls;

namespace Urna.Admin.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
    }

    /// <summary>Janela estreita: menu lateral e margens menores.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 900;
        SidebarColumn.Width = new GridLength(narrow ? 200 : 250);
        PageHost.Margin = narrow ? new Thickness(20, 20, 20, 24) : new Thickness(40, 36, 40, 36);
    }
}
