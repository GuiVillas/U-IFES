using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Users;

namespace Urna.Admin.ViewModels;

public abstract class ScreenViewModel : ObservableObject
{
    private string? _error;
    private string? _info;
    private bool _isBusy;

    public string? Error
    {
        get => _error;
        protected set { if (Set(ref _error, value)) Raise(nameof(HasError)); }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    public string? Info
    {
        get => _info;
        protected set { if (Set(ref _info, value)) Raise(nameof(HasInfo)); }
    }

    public bool HasInfo => !string.IsNullOrEmpty(_info);

    public bool IsBusy
    {
        get => _isBusy;
        protected set { if (Set(ref _isBusy, value)) Raise(nameof(IsIdle)); }
    }

    public bool IsIdle => !_isBusy;

    /// <summary>Mensagem + tipo + início da pilha, para diagnosticar erros inesperados.</summary>
    protected static string Describe(Exception ex)
    {
        string[] stack = (ex.StackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return $"{ex.Message} [{ex.GetType().Name}]\n" + string.Join("\n", stack.Take(6).Select(l => l.Trim()));
    }

    /// <summary>Falha: guarda o erro e mostra um toast vermelho.</summary>
    protected void Fail(string message)
    {
        Error = message;
        ToastService.Show(ToastKind.Error, message);
    }

    /// <summary>Dado faltando ou inválido: guarda o erro e mostra um toast de atenção.</summary>
    protected void Warn(string message)
    {
        Error = message;
        ToastService.Show(ToastKind.Warning, message);
    }

    /// <summary>Operação concluída: toast verde.</summary>
    protected void Succeed(string message)
    {
        Info = message;
        ToastService.Show(ToastKind.Success, message);
    }

    /// <summary>Informação neutra: toast informativo.</summary>
    protected void Notice(string message, int? seconds = null)
    {
        Info = message;
        ToastService.Show(ToastKind.Info, message, seconds);
    }

    /// <summary>Texto amigável para erros esperados dos serviços; erros inesperados mostram o diagnóstico.</summary>
    protected static string Friendly(Exception ex)
    {
        if (ex is AccessDeniedException or ElectionLockedException or InvalidOperationException or ArgumentException)
        {
            string message = ex.Message;
            int cut = message.IndexOf(" (Parameter", StringComparison.Ordinal);
            return cut > 0 ? message[..cut] : message;
        }

        return "Erro inesperado: " + Describe(ex);
    }
}
