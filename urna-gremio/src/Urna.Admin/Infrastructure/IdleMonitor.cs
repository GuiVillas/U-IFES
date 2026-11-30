using System.Windows.Input;
using System.Windows.Threading;

namespace Urna.Admin.Infrastructure;

/// <summary>Dispara um evento quando não há teclado/mouse por um tempo. Só roda enquanto ativo.</summary>
public sealed class IdleMonitor : IDisposable
{
    private readonly TimeSpan _timeout;
    private readonly DispatcherTimer _timer;
    private DateTime _lastInput = DateTime.UtcNow;
    private bool _active;

    public IdleMonitor(TimeSpan timeout)
    {
        _timeout = timeout;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Min(5, Math.Max(1, timeout.TotalSeconds / 2))) };
        _timer.Tick += (_, _) =>
        {
            if (_active && DateTime.UtcNow - _lastInput >= _timeout)
            {
                Stop();
                TimedOut?.Invoke();
            }
        };
        InputManager.Current.PreProcessInput += OnInput;
    }

    public event Action? TimedOut;

    public void Start()
    {
        _lastInput = DateTime.UtcNow;
        _active = true;
        _timer.Start();
    }

    public void Stop()
    {
        _active = false;
        _timer.Stop();
    }

    private void OnInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseEventArgs or KeyboardEventArgs)
            _lastInput = DateTime.UtcNow;
    }

    public void Dispose()
    {
        Stop();
        InputManager.Current.PreProcessInput -= OnInput;
    }
}
