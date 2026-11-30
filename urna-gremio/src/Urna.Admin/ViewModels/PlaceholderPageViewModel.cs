namespace Urna.Admin.ViewModels;

public sealed class PlaceholderPageViewModel : ScreenViewModel
{
    public PlaceholderPageViewModel(string title, string message)
    {
        Title = title;
        Message = message;
    }

    public string Title { get; }
    public string Message { get; }
}
