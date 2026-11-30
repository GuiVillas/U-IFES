using System.Windows;
using System.Windows.Controls;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class SettingsPageView : UserControl
{
    public SettingsPageView()
    {
        InitializeComponent();
    }

    private void OnSave(object sender, RoutedEventArgs e) => (DataContext as SettingsPageViewModel)?.Save();

    private void OnDiscard(object sender, RoutedEventArgs e) => (DataContext as SettingsPageViewModel)?.Discard();
}
