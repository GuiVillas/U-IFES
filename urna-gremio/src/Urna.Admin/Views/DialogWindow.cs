using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Urna.Admin.Views;

/// <summary>
/// Janela de diálogo no estilo do sistema (barra de título própria, borda reta). O visual vem do estilo
/// implícito em Theme.xaml; as janelas de diálogo herdam desta classe.
/// </summary>
public class DialogWindow : Window
{
    public DialogWindow()
    {
        // Propriedades de janela ficam no código (setters de estilo em Window falham em alguns casos).
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(StyleProperty, "DialogWindowStyle");
        Loaded += (_, _) => CenterOnOwner();
    }

    // Com SizeToContent o CenterOwner do WPF calcula a posição antes do tamanho final; centralizamos à mão.
    private void CenterOnOwner()
    {
        Window? host = Owner ?? Application.Current?.MainWindow;
        if (host is null || !host.IsVisible || host.WindowState == WindowState.Minimized)
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + (area.Height - ActualHeight) / 2;
            return;
        }

        Left = host.Left + (host.ActualWidth - ActualWidth) / 2;
        Top = host.Top + (host.ActualHeight - ActualHeight) / 2;
        if (host.WindowState == WindowState.Maximized)
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + (area.Height - ActualHeight) / 2;
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("PART_Header") is UIElement header)
        {
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch (InvalidOperationException) { }
                }
            };
        }

        if (GetTemplateChild("PART_Close") is Button close)
        {
            close.Click += (_, _) =>
            {
                try { DialogResult = false; } catch (InvalidOperationException) { Close(); }
            };
        }
    }
}
