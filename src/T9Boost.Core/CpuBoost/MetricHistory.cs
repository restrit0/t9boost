using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.CpuBoost;

public enum CpuMetric
{
    Temperature,
    Load,
    Clock,
    Power,
}

/// <summary>Última hora de leituras, com memória fixa: um ponto a cada dois segundos, no máximo.</summary>
public sealed class MetricHistory
{
    private const int Capacity = 1800;
    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.9);
    private readonly Lock _gate = new();
    private readonly (DateTime Taken, float Temperature, float Load, float Clock, float Power)[] _points = new (DateTime, float, float, float, float)[Capacity];
    private int _count, _next;
    private DateTime _last;

    public double? MaximumMhz { get; private set; }

    public void Add(LiveSample sample)
    {
        lock (_gate)
        {
            if (sample.CpuMhz is { } mhz && mhz > (MaximumMhz ?? 0)) MaximumMhz = mhz;
            if (sample.TakenUtc - _last < Spacing && sample.TakenUtc >= _last) return;
            _last = sample.TakenUtc;
            _points[_next] = (sample.TakenUtc, Value(sample.CpuTemperature), Value(sample.CpuPercent), Value(sample.CpuMhz), Value(sample.CpuWatts));
            _next = (_next + 1) % Capacity;
            _count = Math.Min(_count + 1, Capacity);
        }

        static float Value(double? value) => value is { } v ? (float)v : float.NaN;
    }

    /// <summary>Médias em intervalos iguais dentro do período. Intervalos sem leitura não aparecem, em vez de virarem zero.</summary>
    public IReadOnlyList<double> Read(CpuMetric metric, TimeSpan period, DateTime nowUtc, int buckets = 120)
    {
        var sums = new double[buckets];
        var counts = new int[buckets];
        lock (_gate)
            for (var i = 0; i < _count; i++)
            {
                var point = _points[(_next - 1 - i + Capacity) % Capacity];
                var age = nowUtc - point.Taken;
                if (age > period) break;
                var value = metric switch { CpuMetric.Temperature => point.Temperature, CpuMetric.Load => point.Load, CpuMetric.Clock => point.Clock, _ => point.Power };
                if (float.IsNaN(value) || age < TimeSpan.Zero) continue;
                var bucket = Math.Clamp((int)((1 - age / period) * buckets), 0, buckets - 1);
                sums[bucket] += value;
                counts[bucket]++;
            }

        var result = new List<double>(buckets);
        for (var i = 0; i < buckets; i++)
            if (counts[i] > 0) result.Add(sums[i] / counts[i]);
        return result;
    }
}
