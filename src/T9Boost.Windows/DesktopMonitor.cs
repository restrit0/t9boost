using System.ComponentModel;
using System.Diagnostics;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// FPS do desktop: o mesmo medidor dos jogos, apontado para o compositor do Windows (dwm.exe) da sessão do usuário. É uma fonte separada: não
/// conhece jogos, não grava partidas e só existe enquanto alguém a mostra e nenhum jogo está aberto.
/// </summary>
/// <param name="source">Quem pode medir agora; nulo sem permissão.</param>
public sealed class DesktopMonitor(Func<IFrameSource?> source) : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6), Quiet = TimeSpan.FromSeconds(15), LongestWait = TimeSpan.FromMinutes(1);
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private Task _capture = Task.CompletedTask;
    private volatile DesktopRate? _rate;
    private volatile bool _full;

    public Func<int?> Compositor { get; init; } = FindCompositor;

    /// <summary>Nulo quando não há medição: nunca um número antigo nem a frequência do monitor.</summary>
    public double? Fps => _rate?.Current;

    /// <summary>Alguém quer ver o FPS do desktop agora?</summary>
    public void Set(bool wanted)
    {
        lock (_gate)
        {
            if (wanted == _stop is not null) return;
            if (wanted) Start();
            else Stop();
        }
    }

    /// <summary>A permissão acabou de chegar ou de sair.</summary>
    public void Restart()
    {
        lock (_gate)
        {
            if (_stop is null) return;
            Stop();
            Start();
        }
    }

    /// <summary>Espera o medidor fechar a sessão de eventos do Windows.</summary>
    public void Dispose()
    {
        Set(false);
        _capture.Wait(TimeSpan.FromSeconds(9));
    }

    internal static int? FindCompositor()
    {
        using var own = Process.GetCurrentProcess();
        int? found = null;
        foreach (var process in Process.GetProcessesByName("dwm"))
            using (process)
                if (process.SessionId == own.SessionId) found = process.Id;
        return found;
    }

    private void Stop()
    {
        _stop?.Cancel();
        _stop = null;
        _rate = null; // Na hora: o número do desktop não pode aparecer ao lado de um jogo.
    }

    private void Start()
    {
        var stop = _stop = new();
        var previous = _capture;
        _capture = Task.Run(async () =>
        {
            try
            {
                await previous.ConfigureAwait(false); // Um medidor por vez.
                await MeasureAsync(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Um jogo abriu ou o painel fechou.
            }
            catch (Exception e)
            {
                LocalLog.Error("FPS do desktop.", e);
            }
        });
    }

    private async Task MeasureAsync(CancellationToken cancellation)
    {
        var wait = TimeSpan.FromSeconds(1);
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source() is not { } frames) return; // Restart retoma quando a permissão chegar.
            if (Compositor() is { } process && await FollowAsync(frames, process, cancellation).ConfigureAwait(false)) wait = TimeSpan.FromSeconds(1);
            else
            {
                LocalLog.Info($"FPS do desktop: sem quadros no modo {(_full ? "completo" : "leve")}.");
                _full = !_full;
            }

            // Sem resultado, insiste cada vez com menos frequência.
            await Task.Delay(wait, cancellation).ConfigureAwait(false);
            wait = wait * 2 < LongestWait ? wait * 2 : LongestWait;
        }
    }

    /// <returns>Verdadeiro se houve quadros. Só volta quando o compositor muda, o medidor termina ou nada chega.</returns>
    private async Task<bool> FollowAsync(IFrameSource frames, int process, CancellationToken cancellation)
    {
        var rate = new DesktopRate();
        long received = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var run = frames.RunAsync(process, _full ? FrameDetail.DesktopFull : FrameDetail.Desktop, frame =>
        {
            rate.Add(frame.SwapChain, frame.Milliseconds);
            if (Interlocked.Increment(ref received) == 1 && !stop.IsCancellationRequested) _rate = rate;
        }, stop.Token);
        try
        {
            for (long seen = 0; ;)
            {
                await Task.WhenAny(run, Task.Delay(seen == 0 ? Patience : Quiet, cancellation)).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                var now = Interlocked.Read(ref received);
                // Silêncio é tela parada, a menos que o Windows tenha trocado de compositor.
                if (run.IsCompleted || now == 0 || (now == seen && Compositor() != process)) return now > 0;
                seen = now;
            }
        }
        finally
        {
            if (_rate == rate) _rate = null;
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await run.ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or Win32Exception or IOException)
            {
                // Encerrado por aqui, ou o medidor não abriu: quem chamou decide quando tentar de novo.
            }
        }
    }
}
