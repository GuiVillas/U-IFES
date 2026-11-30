using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Urna.Admin.ViewModels;

namespace Urna.Admin.Views;

public partial class SlatesPageView : UserControl
{
    private const double SideBySideMinWidth = 880;
    private bool? _wide;

    public SlatesPageView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SlatesPageViewModel old)
                old.PropertyChanged -= OnVmPropertyChanged;
            if (e.NewValue is SlatesPageViewModel current)
                current.PropertyChanged += OnVmPropertyChanged;
        };
    }

    /// <summary>Janela larga: simulação à direita do formulário. Janela estreita: simulação acima do conteúdo.</summary>
    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = e.NewSize.Width >= SideBySideMinWidth;
        if (_wide == wide)
            return;

        _wide = wide;
        if (wide)
        {
            Grid.SetRow(MainPanel, 0); Grid.SetColumn(MainPanel, 0); Grid.SetColumnSpan(MainPanel, 1);
            Grid.SetRow(PreviewPanel, 0); Grid.SetColumn(PreviewPanel, 1); Grid.SetColumnSpan(PreviewPanel, 1);
            PreviewPanel.Width = 388;
            PreviewPanel.Margin = new Thickness(24, 0, 0, 0);
        }
        else
        {
            Grid.SetRow(PreviewPanel, 0); Grid.SetColumn(PreviewPanel, 0); Grid.SetColumnSpan(PreviewPanel, 2);
            Grid.SetRow(MainPanel, 1); Grid.SetColumn(MainPanel, 0); Grid.SetColumnSpan(MainPanel, 2);
            PreviewPanel.Width = double.NaN;
            PreviewPanel.Margin = new Thickness(0, 0, 0, 20);
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SlatesPageViewModel.HasPreview) && Vm is { HasPreview: true })
            Dispatcher.BeginInvoke(() => PreviewPanel.BringIntoView());
    }

    private SlatesPageViewModel? Vm => DataContext as SlatesPageViewModel;

    private static T? Context<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private void OnNew(object sender, RoutedEventArgs e) => Vm?.BeginNew();

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Context<SlateItem>(sender) is { } item)
            vm.BeginEdit(item);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || Context<SlateItem>(sender) is not { } item)
            return;

        var dialog = new TypeToConfirmDialog(
            "Remover chapa",
            $"Para remover a chapa \"{item.Name}\", digite o número dela ({item.Number}). Essa ação não pode ser desfeita.",
            item.Number,
            "Remover chapa")
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true)
            vm.Delete(item, dialog.Typed ?? "");
    }

    private void OnPreviewItem(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Context<SlateItem>(sender) is { } item)
            vm.ShowPreview(item);
    }

    private void OnPreviewForm(object sender, RoutedEventArgs e) => Vm?.ShowFormPreview();

    private void OnClosePreview(object sender, RoutedEventArgs e) => Vm?.ClosePreview();

    private void OnCancelForm(object sender, RoutedEventArgs e) => Vm?.CancelForm();

    private void OnSave(object sender, RoutedEventArgs e) => Vm?.Save();

    private void OnChoosePhoto(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
            return;

        var dialog = new OpenFileDialog
        {
            Title = "Escolher foto da chapa",
            Filter = "Imagens PNG ou JPEG|*.png;*.jpg;*.jpeg",
        };

        if (dialog.ShowDialog() != true)
            return;

        byte[]? bytes = vm.PrepareSource(dialog.FileName);
        if (bytes is not null)
            Crop(vm, bytes);
    }

    private void OnReframePhoto(object sender, RoutedEventArgs e)
    {
        if (Vm is { CurrentPhotoBytes: { } bytes } vm)
            Crop(vm, bytes);
    }

    private void Crop(SlatesPageViewModel vm, byte[] bytes)
    {
        PhotoCropDialog cropDialog;
        try
        {
            cropDialog = new PhotoCropDialog(bytes) { Owner = Window.GetWindow(this) };
        }
        catch (Exception)
        {
            vm.ReportUnreadablePhoto();
            return;
        }

        if (cropDialog.ShowDialog() == true && cropDialog.Result is { } cropped)
            vm.SetPhoto(cropped);
    }

    private void OnClearPhoto(object sender, RoutedEventArgs e) => Vm?.ClearPhoto();

    private void OnAddMember(object sender, RoutedEventArgs e) => Vm?.AddMember();

    private void OnRemoveMember(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Context<MemberRow>(sender) is { } row)
            vm.RemoveMember(row);
    }

    private void OnMoveUp(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Context<MemberRow>(sender) is { } row)
            vm.MoveMember(row, -1);
    }

    private void OnMoveDown(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Context<MemberRow>(sender) is { } row)
            vm.MoveMember(row, 1);
    }
}
