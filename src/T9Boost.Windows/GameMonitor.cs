using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// Acompanha a partida em andamento: inicia a captura de quadros, soma as amostras do monitoramento e grava o resultado ao final.
/// Não tem temporizador próprio; quem o alimenta é o monitoramento existente.
/// </summary>
public sealed class GameMonitor(FrameCapture capture, GameSessionStore store) : IDisposable
{
    private readonly Lock _gate = new();
    private GameSessionRecorder? _session;
    private CancellationTokenSource? _stop;
    private Task _capture = Task.CompletedTask;
    private int? _process;

    /// <summary>Aberturas rápidas não viram partida no histórico.</summary>
    public TimeSpan MinimumSession { get; init; } = TimeSpan.FromSeconds(30);

    public GameActivity? Activity { get; private set; }

    /// <summary>Acesso conferido no início da partida, para não consultar o Windows a cada segundo.</summary>
    public CaptureAccess Access { get; private set; } = CaptureAccess.Missing;

    public FrameSnapshot Frames => _session?.Frames.Snapshot() ?? FrameSnapshot.Empty;

    public void Update(GameActivity? activity)
    {
        GameSessionReport? finished = null;
        lock (_gate)
        {
            var changed = activity?.Name != Activity?.Name;
            Activity = activity;
            if (changed)
            {
                finished = Finish();
                if (activity is not null) _session = new(activity.Name, DateTime.UtcNow);
            }

            // O launcher pode dar lugar ao jogo: a captura acompanha o processo que desenha a imagem.
            if (activity?.ProcessId != _process || changed) Capture(activity?.ProcessId);
        }

        if (finished is not null) Save(finished);
    }

    public void Add(LiveSample sample)
    {
        lock (_gate) _session?.Add(sample);
    }

    /// <summary>Espera o medidor encerrar, para ele não continuar aberto depois do T9Boost.</summary>
    public void Dispose()
    {
        Update(null);
        _capture.Wait(TimeSpan.FromSeconds(6));
    }

    private GameSessionReport? Finish()
    {
        var report = _session?.Finish(DateTime.UtcNow);
        _session = null;
        return report?.Duration >= MinimumSession ? report : null;
    }

    private void Save(GameSessionReport report)
    {
        try
        {
            store.Add(report);
        }
        catch (Exception e)
        {
            LocalLog.Error("Gravação do resultado da partida.", e);
        }
    }

    private void Capture(int? process)
    {
        _stop?.Cancel();
        _stop = null;
        _process = process;
        Access = capture.Access;
        if (process is not { } id || _session is not { } session || Access != CaptureAccess.Allowed) return;
        var stop = _stop = new();
        _capture = Task.Run(async () =>
        {
            var main = new MainSwapChain();
            try
            {
                await capture.RunAsync(id, frame =>
                {
                    if (main.Accept(frame.SwapChain)) session.Frames.Add(frame.Milliseconds);
                }, stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Fim da partida.
            }
            catch (Exception e)
            {
                LocalLog.Error("Captura de quadros.", e);
            }
        });
    }
}
