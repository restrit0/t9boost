using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>
/// Distribui amostras do monitoramento às páginas visíveis. Sem páginas interessadas ou com a janela minimizada,
/// nenhuma leitura é feita, a menos que o painel flutuante esteja aberto ou uma partida esteja sendo registrada.
/// </summary>
public sealed class LiveFeed(LiveMonitor monitor, ActivityGuard guard) : IDisposable
{
    private const int HistoryLength = 60;
    private readonly Lock _gate = new();
    private readonly List<LiveSample> _history = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _subscribers, _background;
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

    /// <summary>Ritmo pedido pelo painel flutuante ou pelo registro da partida.</summary>
    public TimeSpan BackgroundInterval { get; set; } = TimeSpan.FromSeconds(1);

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

    /// <summary>Mantém as leituras, com a placa de vídeo e os discos, mesmo sem a janela principal e com um jogo aberto.</summary>
    public void SubscribeBackground(Action<LiveSample> handler)
    {
        Sampled += handler;
        Interlocked.Increment(ref _background);
        EnsureRunning();
        try
        {
            _wake.Release(); // Não espera o intervalo lento que estiver em curso.
        }
        catch (SemaphoreFullException)
        {
            // Já havia um pedido pendente.
        }
    }

    public void UnsubscribeBackground(Action<LiveSample> handler)
    {
        Sampled -= handler;
        Interlocked.Decrement(ref _background);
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
            if (_running || _subscribers + _background == 0 || _stop.IsCancellationRequested) return;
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
                    if (_background == 0 && (_subscribers == 0 || !_visible))
                    {
                        _running = false;
                        return;
                    }

                // Durante um jogo, sem o painel nem registro, apenas CPU e memória, em ritmo lento.
                var background = _background > 0;
                var playing = guard.RunningGame is not null;
                var sample = monitor.Read(includeGpu: background || !playing, includeDrives: background);
                lock (_gate)
                {
                    _history.Add(sample);
                    if (_history.Count > HistoryLength) _history.RemoveAt(0);
                }

                if (_context is null) Sampled?.Invoke(sample);
                else _context.Post(_ => Sampled?.Invoke(sample), null);
                var pageVisible = _visible && _subscribers > 0 && !playing;
                var interval = background ? BackgroundInterval : TimeSpan.FromSeconds(playing ? 5 : 1);
                await _wake.WaitAsync(pageVisible && interval > TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : interval, token).ConfigureAwait(false);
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
