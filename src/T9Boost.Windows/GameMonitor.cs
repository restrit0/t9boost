using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// Acompanha a partida em andamento: inicia a captura de quadros, soma as amostras do monitoramento e grava o resultado ao final.
/// </summary>
public sealed class GameMonitor(Func<IFrameSource?> source, GameSessionStore store) : IDisposable
{
    private readonly Lock _gate = new();
    private GameSessionRecorder? _session;
    private CancellationTokenSource? _stop;
    private Task _capture = Task.CompletedTask;
    private int? _process;
    private Action<PresentedFrame>? _benchmark;

    /// <summary>Processo que só entregou quadros na medição simples. Lembrado para o benchmark não esperar de novo a cada captura.</summary>
    private volatile int _simpleOnly;

    /// <summary>Aberturas rápidas não viram partida no histórico.</summary>
    public TimeSpan MinimumSession { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Espera por quadros antes de tentar outro modo ou outro processo do mesmo jogo.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Processos do jogo, do mais ao menos provável de desenhar a imagem.</summary>
    public Func<IReadOnlyList<int>> Candidates { get; init; } = () => [];

    public GameActivity? Activity { get; private set; }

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

    /// <summary>A permissão chegou com o jogo já aberto: começa a medir na hora.</summary>
    public void Restart()
    {
        lock (_gate)
            if (Activity is not null) Capture(Activity.ProcessId);
    }

    /// <summary>
    /// Troca a medição leve pela detalhada enquanto houver um benchmark, e volta ao terminar. Continua sendo uma sessão de medição por vez:
    /// o painel e o registro da partida seguem recebendo os mesmos quadros. A detalhada depende de o driver de vídeo confirmar cada quadro;
    /// sem essa confirmação, a simples continua o benchmark, e o que só a detalhada mede fica indisponível.
    /// </summary>
    public void Benchmark(Action<PresentedFrame>? frame)
    {
        lock (_gate)
        {
            if (_benchmark is null && frame is null) return;
            _benchmark = frame;
            if (Activity is not null) Capture(Activity.ProcessId);
        }
    }

    public void Add(LiveSample sample)
    {
        lock (_gate) _session?.Add(sample);
    }

    /// <summary>Espera o medidor encerrar, para ele não continuar aberto depois do T9Boost.</summary>
    public void Dispose()
    {
        Update(null);
        _capture.Wait(TimeSpan.FromSeconds(9));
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
        if (process is not { } id || _session is not { } session || source() is null) return;
        var stop = _stop = new();
        var previous = _capture;
        _capture = Task.Run(async () =>
        {
            try
            {
                await previous.ConfigureAwait(false); // Uma sessão de medição por vez.
                stop.Token.ThrowIfCancellationRequested();
                await MeasureAsync(id, session, stop.Token).ConfigureAwait(false);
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

    /// <summary>
    /// Começa pelo modo leve no processo mais provável. Sem quadros, alterna para o modo que cobre qualquer API gráfica e depois passa
    /// para o próximo processo do jogo. Quando encontra quadros, permanece ali.
    /// </summary>
    private async Task MeasureAsync(int process, GameSessionRecorder session, CancellationToken cancellation)
    {
        for (var attempt = 0;; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source() is not { } frames) return; // A permissão deixou de valer; Restart retoma quando ela voltar.
            var candidates = Candidates().Prepend(process).Distinct().ToList();
            var target = candidates[attempt / 2 % candidates.Count];
            var benchmark = _benchmark;
            var detail = benchmark is not null
                ? attempt % 2 == 1 || _simpleOnly == target ? FrameDetail.Light : FrameDetail.Benchmark
                : attempt % 2 == 1 ? FrameDetail.EveryApi : FrameDetail.Light;
            // Depois de tentar tudo, insiste com menos frequência: o jogo pode estar minimizado.
            var patience = attempt < 2 * candidates.Count ? Patience : Patience * 3;
            var main = new MainSwapChain();
            long received = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var run = frames.RunAsync(target, detail, frame =>
            {
                Interlocked.Increment(ref received);
                if (main.Accept(frame.SwapChain)) session.Frames.Add(frame.Milliseconds);
                if (benchmark is null) return;
                if (detail == FrameDetail.Light) _simpleOnly = target;
                benchmark(frame);
            }, stop.Token);

            long seen = 0;
            for (var silent = 0; !run.IsCompleted && !cancellation.IsCancellationRequested && silent < (seen == 0 ? 1 : 4);)
            {
                await Task.WhenAny(run, Task.Delay(patience, cancellation)).ConfigureAwait(false);
                var now = Interlocked.Read(ref received);
                silent = now == seen ? silent + 1 : 0;
                seen = now;
            }

            var ended = run.IsCompleted;
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                // Sempre espera o medidor fechar, inclusive no encerramento: sem isso ele ficaria aberto sem o T9Boost.
                await run.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // Só esta tentativa terminou.
            }

            cancellation.ThrowIfCancellationRequested();

            if (seen > 0) attempt = -1; // Já houve quadros: recomeça pelo modo leve.
            else LocalLog.Info($"Sem quadros no processo {target}, modo {detail}.");
            if (ended) await Task.Delay(TimeSpan.FromSeconds(1), cancellation).ConfigureAwait(false);
        }
    }
}
