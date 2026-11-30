namespace Urna.Admin.ViewModels;

public sealed class ErrorViewModel : ScreenViewModel
{
    public ErrorViewModel(string title, string message)
    {
        Title = title;
        Message = message;
    }

    public string Title { get; }
    public string Message { get; }
}
