using System.IO.Pipes;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>Pedido que atravessa o canal: três números. Qualquer outra coisa é recusada.</summary>
internal readonly record struct FrameCommand(int Run, int ProcessId, FrameDetail Detail)
{
    public override string ToString() => $"{Run} {ProcessId} {(int)Detail}";

    public static FrameCommand? Parse(string line) =>
        line.Split(' ') is [var run, var process, "0" or "1" or "2" or "3" or "4"] parts && int.TryParse(run, System.Globalization.NumberStyles.None, null, out var r) && int.TryParse(process, System.Globalization.NumberStyles.None, null, out var p) ? new(r, p, (FrameDetail)(parts[2][0] - '0')) : null;
}

/// <summary>Lado administrativo: concede a permissão permanente e mede os processos pedidos até o T9Boost fechar o canal.</summary>
public static class FrameServer
{
    public static void Run(NamedPipeClientStream pipe, Action<ElevatedMessage> send)
    {
        try
        {
            FrameCapturePermission.Set(pipe.SafePipeHandle, allowed: true);
        }
        catch (Exception e)
        {
            // Sem a permissão permanente a medição desta sessão ainda funciona; o T9Boost voltará a pedir na próxima.
            send(new() { Progress = "A permissão permanente não foi gravada: " + e.Message });
        }

        var capture = new FrameCapture(AppContext.BaseDirectory);
        send(new() { Frames = new(0, []) });
        using var reader = new StreamReader(pipe, leaveOpen: true);
        CancellationTokenSource? stop = null;
        var running = Task.CompletedTask;
        try
        {
            while (reader.ReadLine() is { } line)
            {
                Stop();
                if (FrameCommand.Parse(line) is not { Run: > 0, ProcessId: > 4 } command) continue;
                var current = stop = new CancellationTokenSource();
                running = Task.Run(() => MeasureAsync(capture, command, send, current.Token));
            }
        }
        finally
        {
            Stop();
        }

        void Stop()
        {
            stop?.Cancel();
            running.Wait(TimeSpan.FromSeconds(6));
            stop = null;
        }
    }

    private static async Task MeasureAsync(FrameCapture capture, FrameCommand command, Action<ElevatedMessage> send, CancellationToken cancellation)
    {
        var gate = new Lock();
        var pending = new List<PresentedFrame>();
        void Flush(bool ended)
        {
            List<PresentedFrame> batch;
            lock (gate)
            {
                if (pending.Count == 0 && !ended) return;
                batch = pending;
                pending = [];
            }

            try
            {
                send(new() { Frames = new(command.Run, batch, ended) });
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // Canal fechado: a leitura do canal encerra o processo.
            }
        }

        // Agrupa os quadros: um envio a cada 200 ms custa muito menos do que um por quadro.
        await using (new Timer(_ => Flush(false), null, 200, 200))
        {
            try
            {
                await capture.RunAsync(command.ProcessId, command.Detail, frame =>
                {
                    lock (gate) pending.Add(frame);
                }, cancellation).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
            {
                // Trocou de processo, parou ou o medidor falhou: quem pediu decide o que tentar.
            }
        }

        Flush(true);
    }
}

public enum FrameSessionState
{
    Off,
    Starting,
    Running,
    Declined,
    Failed,
}

/// <summary>
/// Medição pelo processo administrativo, com uma autorização. Existe para o FPS aparecer imediatamente: a permissão permanente
/// só passa a valer na próxima entrada no Windows, e a partir daí este processo não é mais usado.
/// </summary>
public sealed class ElevatedFrameSession(ElevatedRunner runner) : IFrameSource, IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private Task _session = Task.CompletedTask;
    private StreamWriter? _commands;
    private (int Run, Action<PresentedFrame> Frame, TaskCompletionSource Ended)? _current;
    private int _runs;

    public FrameSessionState State { get; private set; }
    public event Action? Changed;

    public void Start()
    {
        CancellationTokenSource stop;
        lock (_gate)
        {
            if (_stop is not null) return;
            stop = _stop = new();
        }

        Set(FrameSessionState.Starting);
        _session = Task.Run(() => KeepAsync(stop));
    }

    public async Task RunAsync(int processId, FrameDetail detail, Action<PresentedFrame> frame, CancellationToken cancellation)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int run;
        lock (_gate)
        {
            if (_commands is null) throw new InvalidOperationException("O medidor administrativo não está aberto.");
            _current?.Ended.TrySetResult();
            run = ++_runs;
            _current = (run, frame, ended);
            _commands.WriteLine(new FrameCommand(run, processId, detail));
        }

        try
        {
            await ended.Task.WaitAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
                if (_current?.Run == run)
                {
                    _current = null;
                    Quietly(() => _commands?.WriteLine(new FrameCommand(0, 0, FrameDetail.Light)));
                }
        }
    }

    public void Stop()
    {
        lock (_gate) _stop?.Cancel();
    }

    public void Dispose()
    {
        Stop();
        _session.Wait(TimeSpan.FromSeconds(8));
    }

    private async Task KeepAsync(CancellationTokenSource stop)
    {
        var result = FrameSessionState.Off;
        StreamWriter? commands = null;
        try
        {
            await runner.RunAsync(ElevatedOperation.MeasureFrames, [], false, null, stop.Token, message =>
            {
                if (message.Error is { } error) throw new InvalidOperationException(error);
                if (message.Frames is not { } batch) return;
                if (batch.Run == 0)
                {
                    lock (_gate) _commands = commands;
                    Set(FrameSessionState.Running);
                    return;
                }

                (int Run, Action<PresentedFrame> Frame, TaskCompletionSource Ended)? target;
                lock (_gate) target = _current;
                if (target is not { } current || current.Run != batch.Run) return; // Sobra da medição anterior.
                foreach (var frame in batch.Items) current.Frame(frame);
                if (batch.Ended) current.Ended.TrySetResult();
            }, writer => commands = writer).ConfigureAwait(false);
        }
        catch (ElevationDeclinedException)
        {
            result = FrameSessionState.Declined;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Encerramento do T9Boost.
        }
        catch (Exception e)
        {
            LocalLog.Error("Medição de FPS pelo processo administrativo.", e);
            result = FrameSessionState.Failed;
        }

        lock (_gate)
        {
            _stop = null;
            _commands = null;
            _current?.Ended.TrySetResult();
            _current = null;
        }

        stop.Dispose();
        Set(result);
    }

    private static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // O processo administrativo já terminou.
        }
    }

    private void Set(FrameSessionState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
