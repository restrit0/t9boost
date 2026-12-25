using CommunityToolkit.Mvvm.ComponentModel;
using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;

namespace T9Boost.App.ViewModels;

/// <summary>Gráfico do histórico, usado pela visão geral do CPU Boost e pelo Fan Boost sobre as mesmas leituras.</summary>
public sealed partial class HistoryChart : ObservableObject
{
    private readonly MetricHistory _history;

    public static IReadOnlyList<Choice<CpuMetric>> ProcessorMetrics { get; } = [new("Temperatura", CpuMetric.Temperature), new("Uso", CpuMetric.Load), new("Frequência", CpuMetric.Clock), new("Consumo", CpuMetric.Power)];
    public static IReadOnlyList<Choice<CpuMetric>> CoolingMetrics { get; } =
        [new("Processador, °C", CpuMetric.Temperature), new("Placa de vídeo, °C", CpuMetric.Graphics), new("Rotação do cooler", CpuMetric.FanSpeed), new("Velocidade pedida", CpuMetric.FanRequest), new("Uso", CpuMetric.Load), new("Consumo", CpuMetric.Power)];

    public HistoryChart(MetricHistory history, IReadOnlyList<Choice<CpuMetric>> metrics) => (_history, Metrics, _metric, _period) = (history, metrics, metrics[0], Periods[1]);

    public IReadOnlyList<Choice<CpuMetric>> Metrics { get; }
    public IReadOnlyList<Choice<TimeSpan>> Periods { get; } = [new("1 min", TimeSpan.FromMinutes(1)), new("5 min", TimeSpan.FromMinutes(5)), new("15 min", TimeSpan.FromMinutes(15)), new("60 min", TimeSpan.FromMinutes(60)), new("Sessão", MetricHistory.Session)];

    [ObservableProperty] private Choice<CpuMetric> _metric;
    [ObservableProperty] private Choice<TimeSpan> _period;
    [ObservableProperty] private IReadOnlyList<double> _points = [];
    [ObservableProperty] private string _note = "";

    partial void OnMetricChanged(Choice<CpuMetric> value) => Draw();
    partial void OnPeriodChanged(Choice<TimeSpan> value) => Draw();

    public void Draw()
    {
        var values = _history.Read(Metric.Value, Period.Value, DateTime.UtcNow);
        if (values.Count == 0)
        {
            (Points, Note) = ([], "Sem leituras neste período.");
            return;
        }

        var highest = 100 / Math.Max(1, values.Max());
        var (scale, format, unit) = Metric.Value switch
        {
            CpuMetric.Temperature or CpuMetric.Graphics => (1.0, "0 °C", ""), CpuMetric.Load or CpuMetric.FanRequest => (1.0, "0'%'", ""), CpuMetric.Clock => (highest, "N0", " MHz"), CpuMetric.FanSpeed => (highest, "N0", " RPM"), _ => (highest, "0 W", ""),
        };
        Points = [.. values.Select(v => v * scale)];
        string Text(double v) => v.ToString(format, Format.Culture) + unit;
        Note = $"Mínimo {Text(values.Min())}  ·  média {Text(values.Average())}  ·  máximo {Text(values.Max())}";
    }
}
