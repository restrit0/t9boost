using System.Diagnostics;
using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Fans;

namespace T9Boost.Windows.Fans;

public enum FanSessionState
{
    Off,
    Starting,
    Running,
    Declined,
    Failed,
}

/// <summary>
/// Mantém o processo administrativo do Fan Boost, com uma autorização por vez. Enquanto ele existe, é dele que vem a temperatura do
/// processador, e o leitor separado é dispensado: nunca há dois lendo os mesmos sensores.
/// </summary>
public sealed class FanSession(ElevatedRunner runner, CpuSensorSession sensor) : IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private Task _run = Task.CompletedTask;
    private StreamWriter? _commands;
    private (CoolingStatus Status, long Stamp)? _last;

    public FanSessionState State { get; private set; }

    /// <summary>Motivo da última falha, pronto para o usuário.</summary>
    public string? Error { get; private set; }

    /// <summary>Uma situação antiga não é repetida como se fosse atual.</summary>
    public CoolingStatus? Current => _last is { } last && Stopwatch.GetElapsedTime(last.Stamp) < TimeSpan.FromSeconds(6) ? last.Status : null;

    public event Action? Changed;
    public event Action<CoolingStatus>? Received;

    /// <summary>Pede a autorização do Windows e espera a primeira leitura ou a falha.</summary>
    public async Task<FanSessionState> StartAsync()
    {
        CancellationTokenSource stop;
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_stop is not null) return State;
            stop = _stop = new();
        }

        Error = null;
        Set(FanSessionState.Starting);
        _run = Task.Run(() => KeepAsync(stop, answered));
        await answered.Task.ConfigureAwait(false);
        return State;
    }

    /// <returns>Falso se o processo administrativo não está mais aberto.</returns>
    public bool Send(FanCommand command)
    {
        lock (_gate)
            try
            {
                if (_commands is null) return false;
                _commands.WriteLine(JsonSerializer.Serialize(command, ElevatedJson.Default.FanCommand));
                return true;
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                return false;
            }
    }

    /// <summary>Devolve tudo à BIOS, espera a confirmação e encerra o processo administrativo.</summary>
    /// <returns>As ventoinhas cuja devolução não foi confirmada.</returns>
    public async Task<IReadOnlyList<FanStatus>> StopAsync()
    {
        IReadOnlyList<FanStatus> left = [];
        if (Send(new(FanRequest.Release)))
        {
            var clock = Stopwatch.StartNew();
            do
            {
                await Task.Delay(300).ConfigureAwait(false);
                left = _last?.Status.Fans.Where(f => f.Requested is not null || f.State is FanState.Unrestored or FanState.Applying or FanState.Controlled).ToList() ?? [];
            }
            while (State == FanSessionState.Running && clock.Elapsed < TimeSpan.FromSeconds(10) && (clock.Elapsed < TimeSpan.FromSeconds(2.5) || left.Any(f => f.State != FanState.Unrestored)));
        }

        lock (_gate) _stop?.Cancel();
        await _run.ConfigureAwait(false);
        return left;
    }

    /// <summary>Fechar o canal basta: o outro lado devolve o controle antes de sair.</summary>
    public void Dispose()
    {
        lock (_gate) _stop?.Cancel();
        _run.Wait(TimeSpan.FromSeconds(8));
    }

    private async Task KeepAsync(CancellationTokenSource stop, TaskCompletionSource answered)
    {
        var result = FanSessionState.Off;
        StreamWriter? commands = null;
        try
        {
            await runner.RunAsync(ElevatedOperation.FanControl, [], false, null, stop.Token, message =>
            {
                if (message.Error is { } error) throw new InvalidOperationException(error);
                if (message.Cooling is not { } status) return;
                _last = (status, Stopwatch.GetTimestamp());
                sensor.Feed(message.Cpu);
                if (State != FanSessionState.Running)
                {
                    lock (_gate) _commands = commands;
                    Set(FanSessionState.Running);
                    answered.TrySetResult();
                }

                Received?.Invoke(status);
            }, writer =>
            {
                commands = writer;
                _ = sensor.LendAsync(); // Só depois da autorização: enquanto isso, a temperatura continua aparecendo.
            }).ConfigureAwait(false);
            if (!stop.IsCancellationRequested) throw new InvalidOperationException("O controle das ventoinhas foi interrompido.");
        }
        catch (ElevationDeclinedException)
        {
            result = FanSessionState.Declined;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Desligado pelo usuário ou encerramento.
        }
        catch (Exception e)
        {
            LocalLog.Error("Controle das ventoinhas.", e);
            Error = $"{(e is InvalidOperationException ? e.Message : "O controle das ventoinhas foi interrompido.")}{(State == FanSessionState.Running ? " Elas voltaram para a BIOS ou, se isso não foi possível, ficaram em 100% até o PC reiniciar." : "")}";
            result = FanSessionState.Failed;
        }

        lock (_gate) (_stop, _commands, _last) = (null, null, null);
        stop.Dispose();
        sensor.TakeBack();
        Set(result);
        answered.TrySetResult();
    }

    private void Set(FanSessionState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
