using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>
/// Distribui amostras do monitoramento às páginas visíveis. Sem páginas interessadas, com a janela minimizada ou com um jogo aberto,
/// nenhuma leitura é feita.
/// </summary>
public sealed class LiveFeed(LiveMonitor monitor, ActivityGuard guard) : IDisposable
{
    private const int HistoryLength = 60;
    private readonly Lock _gate = new();
    private readonly List<LiveSample> _history = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private int _subscribers;
    private bool _running;
    private volatile bool _visible = true;

    public event Action<LiveSample>? Sampled;

    /// <summary>Usado em segundo plano: nenhuma leitura enquanto a janela não está visível.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            if (value) EnsureRunning();
        }
    }

    public IReadOnlyList<LiveSample> History
    {
        get
        {
            lock (_gate) return [.. _history];
        }
    }

    public void Subscribe(Action<LiveSample> handler)
    {
        Sampled += handler;
        Interlocked.Increment(ref _subscribers);
        EnsureRunning();
    }

    public void Unsubscribe(Action<LiveSample> handler)
    {
        Sampled -= handler;
        Interlocked.Decrement(ref _subscribers);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private void EnsureRunning()
    {
        lock (_gate)
        {
            if (_running || _subscribers == 0 || _stop.IsCancellationRequested) return;
            _running = true;
        }

        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        try
        {
            var token = _stop.Token;
            while (!token.IsCancellationRequested)
            {
                lock (_gate)
                    if (_subscribers == 0 || !_visible)
                    {
                        _running = false;
                        return;
                    }

                // Durante um jogo, apenas CPU e memória, em ritmo lento.
                var playing = guard.RunningGame is not null;
                var sample = monitor.Read(includeGpu: !playing);
                lock (_gate)
                {
                    _history.Add(sample);
                    if (_history.Count > HistoryLength) _history.RemoveAt(0);
                }

                if (_context is null) Sampled?.Invoke(sample);
                else _context.Post(_ => Sampled?.Invoke(sample), null);
                await Task.Delay(playing ? 5000 : 1000, token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // Encerramento do aplicativo.
        }
        catch (Exception e)
        {
            LocalLog.Error("Monitoramento interrompido.", e);
            lock (_gate) _running = false;
        }
    }
}
