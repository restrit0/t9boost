namespace T9Boost.Core.Performance;

/// <summary>Mínima, média, máxima e histórico de um sensor durante a sessão, com memória limitada.</summary>
public sealed class ThermalHistory(int capacity = 240)
{
    private readonly List<double> _points = [];
    private double _sum, _pending;
    private int _pendingCount, _stride = 1;

    public double? Current { get; private set; }
    public double? Minimum { get; private set; }
    public double? Maximum { get; private set; }
    public long Count { get; private set; }
    public double? Average => Count == 0 ? null : _sum / Count;

    /// <summary>Pontos igualmente espaçados desde o início. Quando a lista enche, cada par vira um ponto e o intervalo dobra.</summary>
    public IReadOnlyList<double> Points => _points;

    public void Add(double? celsius)
    {
        Current = celsius;
        if (celsius is not { } value || !double.IsFinite(value)) return;
        Minimum = Minimum is { } low ? Math.Min(low, value) : value;
        Maximum = Maximum is { } high ? Math.Max(high, value) : value;
        _sum += value;
        Count++;
        _pending += value;
        if (++_pendingCount < _stride) return;
        _points.Add(_pending / _pendingCount);
        (_pending, _pendingCount) = (0, 0);
        if (_points.Count < capacity) return;
        for (var i = 0; i < _points.Count / 2; i++) _points[i] = (_points[2 * i] + _points[2 * i + 1]) / 2;
        _points.RemoveRange(_points.Count / 2, _points.Count - _points.Count / 2);
        _stride *= 2;
    }
}

public enum AlertSensitivity
{
    Off,
    Critical,
    NearLimit,
}

/// <summary>Decide quando avisar: exige leituras seguidas, para ignorar picos de um instante, e não repete o aviso por alguns minutos.</summary>
public sealed class ThermalAlert(TimeProvider? clock = null)
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);
    private const int Required = 3;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private DateTimeOffset _last = DateTimeOffset.MinValue;
    private int _streak;

    public bool IsActive => _streak >= Required;

    /// <param name="custom">Temperatura escolhida pelo usuário; zero usa o limite do modelo.</param>
    /// <returns>Verdadeiro no momento em que um aviso novo deve ser mostrado.</returns>
    public bool Update(double? celsius, ThermalLevel level, AlertSensitivity sensitivity, int custom)
    {
        var exceeded = sensitivity != AlertSensitivity.Off && celsius is { } value
            && (custom > 0 ? value >= custom : level >= (sensitivity == AlertSensitivity.Critical ? ThermalLevel.Critical : ThermalLevel.NearLimit));
        _streak = exceeded ? _streak + 1 : 0;
        if (!IsActive || _clock.GetUtcNow() - _last < Quiet) return false;
        _last = _clock.GetUtcNow();
        return true;
    }
}
