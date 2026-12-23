using System.Windows.Threading;

namespace T9Boost.App.Services;

/// <summary>Repassa apenas o progresso mais recente, no máximo dez vezes por segundo, para não sobrecarregar a interface.</summary>
public sealed class UiProgress<T> : IProgress<T>, IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Action<T> _apply;
    private readonly Lock _gate = new();
    private T? _latest;
    private bool _pending;

    public UiProgress(Action<T> apply)
    {
        _apply = apply;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Flush(), Dispatcher.CurrentDispatcher);
        _timer.Start();
    }

    public void Report(T value)
    {
        lock (_gate) (_latest, _pending) = (value, true);
    }

    public void Dispose()
    {
        _timer.Stop();
        Flush();
    }

    private void Flush()
    {
        T? value;
        lock (_gate)
        {
            if (!_pending) return;
            (value, _pending) = (_latest, false);
        }

        _apply(value!);
    }
}
