using System.Globalization;
using System.Text;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.CpuBoost;

public enum CpuMetric
{
    Temperature,
    Load,
    Clock,
    Power,
    Graphics,

    /// <summary>Rotação da ventoinha do processador.</summary>
    FanSpeed,

    /// <summary>Velocidade pedida pelo Fan Boost a essa ventoinha.</summary>
    FanRequest,
}

/// <summary>
/// Leituras da sessão, com memória fixa: a última hora com um ponto a cada dois segundos, no máximo, e as últimas 24 horas com a média
/// de cada minuto.
/// </summary>
public sealed class MetricHistory
{
    /// <summary>Período que representa a sessão inteira.</summary>
    public static readonly TimeSpan Session = TimeSpan.FromHours(24);

    private const int Capacity = 1800, Minutes = 1440;
    private static readonly int Metrics = Enum.GetValues<CpuMetric>().Length;
    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.9);
    private readonly Lock _gate = new();
    private readonly Ring _recent = new(Capacity), _session = new(Minutes);
    private readonly double[] _sums = new double[Metrics];
    private readonly int[] _counts = new int[Metrics];
    private DateTime _last, _minute;

    private sealed class Ring(int capacity)
    {
        private readonly DateTime[] _taken = new DateTime[capacity];
        private readonly float[] _values = new float[capacity * Metrics];
        private int _next;
        public int Count { get; private set; }

        public void Add(DateTime taken, ReadOnlySpan<float> values)
        {
            _taken[_next] = taken;
            values.CopyTo(_values.AsSpan(_next * Metrics));
            _next = (_next + 1) % capacity;
            Count = Math.Min(Count + 1, capacity);
        }

        /// <param name="age">Zero é o ponto mais recente.</param>
        public (DateTime Taken, ReadOnlyMemory<float> Values) this[int age]
        {
            get
            {
                var i = (_next - 1 - age + capacity) % capacity;
                return (_taken[i], _values.AsMemory(i * Metrics, Metrics));
            }
        }
    }

    public double? MaximumMhz { get; private set; }

    /// <param name="fanRequest">Velocidade pedida pelo Fan Boost, quando ele controla.</param>
    public void Add(LiveSample sample, double? fanRequest = null)
    {
        lock (_gate)
        {
            if (sample.CpuMhz is { } mhz && mhz > (MaximumMhz ?? 0)) MaximumMhz = mhz;
            if (sample.TakenUtc - _last < Spacing && sample.TakenUtc >= _last) return;
            _last = sample.TakenUtc;
            Span<float> values = stackalloc float[Metrics];
            values[(int)CpuMetric.Temperature] = Value(sample.CpuTemperature);
            values[(int)CpuMetric.Load] = Value(sample.CpuPercent);
            values[(int)CpuMetric.Clock] = Value(sample.CpuMhz);
            values[(int)CpuMetric.Power] = Value(sample.CpuWatts);
            values[(int)CpuMetric.Graphics] = Value(sample.GpuTemperature);
            values[(int)CpuMetric.FanSpeed] = Value(sample.Fans.FirstOrDefault(f => f.IsProcessor)?.Rpm);
            values[(int)CpuMetric.FanRequest] = Value(fanRequest);
            _recent.Add(sample.TakenUtc, values);

            var minute = new DateTime(sample.TakenUtc.Ticks - sample.TakenUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
            if (minute != _minute) CloseMinute(minute);
            for (var i = 0; i < Metrics; i++)
                if (!float.IsNaN(values[i]))
                {
                    _sums[i] += values[i];
                    _counts[i]++;
                }
        }

        static float Value(double? value) => value is { } v ? (float)v : float.NaN;
    }

    private void CloseMinute(DateTime next)
    {
        if (_minute != default)
        {
            Span<float> averages = stackalloc float[Metrics];
            for (var i = 0; i < Metrics; i++) averages[i] = _counts[i] > 0 ? (float)(_sums[i] / _counts[i]) : float.NaN;
            _session.Add(_minute, averages);
        }

        _minute = next;
        Array.Clear(_sums);
        Array.Clear(_counts);
    }

    /// <summary>Médias em intervalos iguais dentro do período. Intervalos sem leitura não aparecem, em vez de virarem zero.</summary>
    public IReadOnlyList<double> Read(CpuMetric metric, TimeSpan period, DateTime nowUtc, int buckets = 120)
    {
        var sums = new double[buckets];
        var counts = new int[buckets];
        lock (_gate)
        {
            var ring = Choose(ref period, nowUtc);
            for (var i = 0; i < ring.Count; i++)
            {
                var (taken, values) = ring[i];
                var age = nowUtc - taken;
                if (age > period) break;
                var value = values.Span[(int)metric];
                if (float.IsNaN(value) || age < TimeSpan.Zero) continue;
                var bucket = Math.Clamp((int)((1 - age / period) * buckets), 0, buckets - 1);
                sums[bucket] += value;
                counts[bucket]++;
            }
        }

        var result = new List<double>(buckets);
        for (var i = 0; i < buckets; i++)
            if (counts[i] > 0) result.Add(sums[i] / counts[i]);
        return result;
    }

    /// <summary>Uma sessão curta vira o tempo que ela tem: ocupa o gráfico inteiro e usa as leituras completas, não as médias por minuto.</summary>
    private Ring Choose(ref TimeSpan period, DateTime nowUtc)
    {
        if (period == Session)
        {
            var oldest = _session.Count > 0 ? _session[_session.Count - 1].Taken : _recent.Count > 0 ? _recent[_recent.Count - 1].Taken : nowUtc;
            period = TimeSpan.FromTicks(Math.Clamp((nowUtc - oldest).Ticks, TimeSpan.TicksPerMinute, Session.Ticks));
        }

        return period > TimeSpan.FromHours(1) ? _session : _recent;
    }

    /// <summary>Planilha com o período pedido. Uma leitura que não existiu fica vazia, e não zero.</summary>
    public string ToCsv(TimeSpan period, DateTime nowUtc)
    {
        var text = new StringBuilder("Horário;Processador (°C);Uso do processador (%);Frequência (MHz);Consumo (W);Placa de vídeo (°C);Ventoinha do processador (RPM);Velocidade pedida (%)\r\n");
        lock (_gate)
        {
            var ring = Choose(ref period, nowUtc);
            for (var i = ring.Count - 1; i >= 0; i--)
            {
                var (taken, values) = ring[i];
                if (nowUtc - taken > period) continue;
                text.Append(taken.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
                foreach (var value in values.Span) text.Append(';').Append(float.IsNaN(value) ? "" : value.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")));
                text.Append("\r\n");
            }
        }

        return text.ToString();
    }
}
