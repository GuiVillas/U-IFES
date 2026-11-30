using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;

namespace Urna.Admin.Infrastructure;

public enum ToastKind
{
    Success,
    Error,
    Warning,
    Info,
}

/// <summary>Um aviso temporário na tela (toast).</summary>
public sealed class ToastItem
{
    public ToastItem(ToastKind kind, string message)
    {
        Kind = kind;
        Message = message;
        Title = kind switch
        {
            ToastKind.Success => "Sucesso",
            ToastKind.Error => "Erro",
            ToastKind.Warning => "Atenção",
            _ => "Informação",
        };
        DismissCommand = new RelayCommand(() => ToastService.Dismiss(this));
    }

    public ToastKind Kind { get; }
    public string Title { get; }
    public string Message { get; }
    public ICommand DismissCommand { get; }
    internal DispatcherTimer? Timer { get; set; }
}

/// <summary>Fila global de toasts. Sempre usada na thread da interface.</summary>
public static class ToastService
{
    private const int MaxVisible = 4;

    public static ObservableCollection<ToastItem> Items { get; } = new();

    public static void Show(ToastKind kind, string message, int? seconds = null)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        // Mensagem idêntica já na tela: substitui para não empilhar repetidas.
        foreach (ToastItem old in Items.Where(t => t.Kind == kind && t.Message == message).ToList())
            Dismiss(old);

        while (Items.Count >= MaxVisible)
            Dismiss(Items[0]);

        var item = new ToastItem(kind, message);
        Items.Add(item);

        int duration = seconds ?? kind switch
        {
            ToastKind.Success => 4,
            ToastKind.Info => 6,
            ToastKind.Warning => 6,
            _ => 8,
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(duration) };
        timer.Tick += (_, _) => Dismiss(item);
        item.Timer = timer;
        timer.Start();
    }

    public static void Dismiss(ToastItem item)
    {
        item.Timer?.Stop();
        item.Timer = null;
        Items.Remove(item);
    }

    public static void Clear()
    {
        foreach (ToastItem item in Items.ToList())
            Dismiss(item);
    }
}
