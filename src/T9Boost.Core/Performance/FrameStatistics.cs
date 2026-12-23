namespace T9Boost.Core.Performance;

/// <param name="Current">Média do último segundo. Nulo quando o jogo não apresentou quadros recentemente.</param>
/// <param name="Low1">Taxa correspondente ao percentil 99 dos tempos de quadro: 1% dos quadros foi mais lento do que isto.</param>
public sealed record FrameSnapshot(double? Current, double? Low1, double? FrameMs)
{
    public static readonly FrameSnapshot Empty = new(null, null, null);
}

public sealed record FrameTotals(long Frames, double Average, double Minimum, double Maximum, double? Low1, double? Low01, int Spikes, double WorstMs);

/// <summary>
/// Estatísticas de tempo de quadro com custo fixo por quadro e memória limitada. Todos os números vêm de quadros capturados;
/// sem quadros suficientes, o valor é nulo.
/// </summary>
public sealed class FrameStatistics(TimeProvider? clock = null)
{
    private const double BinMs = 0.05;
    private const int Bins = 20_001; // Até 1.000 ms; pausas maiores são telas de carregamento ou jogo minimizado, não quadros.
    private const double RecentMs = 60_000;
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Queue<float> _second = new();
    private readonly Queue<float> _recent = new();
    private readonly int[] _recentBins = new int[Bins];
    private readonly long[] _allBins = new long[Bins];
    private double _secondMs, _recentMs, _allMs, _smooth, _windowMs, _worst;
    private double _minimum = double.MaxValue, _maximum;
    private long _frames;
    private int _windowFrames, _spikes;
    private long _lastFrame;

    public void Add(double ms)
    {
        if (!double.IsFinite(ms) || ms <= 0) return;
        lock (_gate)
        {
            _lastFrame = _clock.GetTimestamp();
            if (ms > 1000)
            {
                // Retoma do zero depois de uma pausa, sem contá-la como travamento.
                _second.Clear();
                (_secondMs, _smooth, _windowMs, _windowFrames) = (0, 0, 0, 0);
                return;
            }

            var bin = (int)(ms / BinMs);
            _allBins[bin]++;
            _frames++;
            _allMs += ms;
            _worst = Math.Max(_worst, ms);
            // Pico: bem acima do ritmo do momento e longo o bastante para ser percebido.
            if (_smooth > 0 && ms > 2.5 * _smooth && ms >= 10) _spikes++;
            _smooth = _smooth == 0 ? ms : _smooth + (Math.Min(ms, 4 * _smooth) - _smooth) * 0.05;

            _second.Enqueue((float)ms);
            _secondMs += (float)ms;
            while (_second.Count > 1 && _secondMs - _second.Peek() >= 1000) _secondMs -= _second.Dequeue();

            _recent.Enqueue((float)ms);
            _recentMs += (float)ms;
            _recentBins[(int)((float)ms / BinMs)]++;
            while (_recentMs > RecentMs)
            {
                var old = _recent.Dequeue();
                _recentMs -= old;
                _recentBins[(int)(old / BinMs)]--;
            }

            _windowMs += ms;
            _windowFrames++;
            if (_windowMs < 1000) return;
            var fps = 1000 * _windowFrames / _windowMs;
            (_minimum, _maximum) = (Math.Min(_minimum, fps), Math.Max(_maximum, fps));
            (_windowMs, _windowFrames) = (0, 0);
        }
    }

    public FrameSnapshot Snapshot()
    {
        lock (_gate)
        {
            if (_frames == 0 || _clock.GetElapsedTime(_lastFrame) > Stale || _secondMs <= 0) return FrameSnapshot.Empty;
            return new(1000 * _second.Count / _secondMs, _recent.Count < 200 ? null : Percentile(_recentBins, _recent.Count, 0.01), _secondMs / _second.Count);
        }
    }

    /// <returns>Nulo se não houve ao menos um segundo de quadros.</returns>
    public FrameTotals? Totals()
    {
        lock (_gate)
        {
            if (_frames == 0 || _maximum == 0) return null;
            return new(_frames, 1000 * _frames / _allMs, _minimum, _maximum, _frames < 200 ? null : Percentile(_allBins, _frames, 0.01), _frames < 2000 ? null : Percentile(_allBins, _frames, 0.001), _spikes, _worst);
        }
    }

    private static double Percentile<T>(T[] bins, long total, double slowest) where T : struct, System.Numerics.INumber<T>
    {
        var remaining = (long)Math.Max(1, Math.Ceiling(total * slowest));
        for (var i = bins.Length - 1; i > 0; i--)
        {
            remaining -= long.CreateChecked(bins[i]);
            if (remaining <= 0) return 1000 / ((i + 0.5) * BinMs);
        }

        return 1000 / (0.5 * BinMs);
    }
}

public readonly record struct PresentedFrame(int ProcessId, string SwapChain, double Milliseconds, string? Mode);

/// <summary>Lê a saída CSV do PresentMon pelo nome das colunas, que muda de posição entre versões.</summary>
public sealed class PresentCsvReader
{
    private int _process = -1, _chain = -1, _time = -1, _mode = -1;

    public bool HasHeader => _time >= 0;

    public PresentedFrame? Read(string line)
    {
        var fields = line.Split(',');
        if (!HasHeader)
        {
            int Find(string name) => Array.FindIndex(fields, f => f.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            if (Find("ProcessID") is var process and >= 0 && Find("msBetweenPresents") is var time and >= 0)
                (_process, _chain, _time, _mode) = (process, Find("SwapChainAddress"), time, Find("PresentMode"));
            return null;
        }

        if (fields.Length <= Math.Max(_process, _time) || !int.TryParse(fields[_process], out var id)
            || !double.TryParse(fields[_time], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms)) return null;
        return new(id, _chain >= 0 && _chain < fields.Length ? fields[_chain] : "", ms, _mode >= 0 && _mode < fields.Length ? fields[_mode] : null);
    }
}

/// <summary>Alguns jogos apresentam mais de uma superfície. Só a principal, com mais quadros, representa o FPS.</summary>
public sealed class MainSwapChain
{
    private readonly Dictionary<string, long> _counts = [];
    private string _main = "";

    public bool Accept(string chain)
    {
        var count = _counts[chain] = _counts.GetValueOrDefault(chain) + 1;
        if (chain != _main && count > _counts.GetValueOrDefault(_main)) _main = chain;
        return chain == _main;
    }
}
