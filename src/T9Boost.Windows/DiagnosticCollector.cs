using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Windows;

/// <summary>Coleta o retrato usado pelo diagnóstico, observando o computador por alguns segundos.</summary>
public sealed class DiagnosticCollector(HardwareProbe hardware, LiveMonitor monitor)
{
    public async Task<SystemSnapshot> CollectAsync(TimeSpan window, IProgress<(double Fraction, string Step)>? progress, CancellationToken cancellation)
    {
        progress?.Report((0.05, "Identificando o hardware"));
        var inventory = await hardware.ReadAsync().ConfigureAwait(false);

        progress?.Report((0.25, "Medindo processador, memória e placa de vídeo"));
        var processes = new ProcessProbe();
        processes.Read();
        monitor.Read();
        var samples = new List<LiveSample>();
        var count = Math.Max(1, (int)window.TotalSeconds);
        for (var i = 0; i < count; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellation).ConfigureAwait(false);
            samples.Add(monitor.Read());
            progress?.Report((0.25 + 0.45 * (i + 1) / count, "Medindo processador, memória e placa de vídeo"));
        }

        var applications = processes.Read();
        return await Task.Run(() =>
        {
            progress?.Report((0.75, "Verificando dispositivos e drivers"));
            var devices = Try("Dispositivos", SystemProbe.DeviceProblems);
            progress?.Report((0.85, "Consultando o log de eventos do Windows"));
            var events = SystemProbe.Events();
            progress?.Report((0.95, "Verificando configurações"));
            var (plan, planName) = SystemProbe.PowerPlan();
            var memory = samples.LastOrDefault(s => s.Memory is not null)?.Memory;

            var unavailable = new List<string>();
            if (samples.All(s => s.CpuTemperature is null)) unavailable.Add("Temperatura do processador: o Windows não a fornece sem um driver de acesso ao hardware, que o T9Boost não instala.");
            if (samples.All(s => s.GpuPercent is null)) unavailable.Add("Sensores da placa de vídeo: nenhum driver compatível de NVIDIA, AMD ou Intel respondeu.");
            if (inventory.Drives.All(d => d.WearPercent is null)) unavailable.Add("Desgaste das unidades (SMART): exige autorização de administrador. Use \"Ler SMART\" na página Hardware.");
            if (events is null) unavailable.Add("Log de eventos do Windows: acesso negado ou serviço parado.");
            unavailable.Add("FPS e frametime: a medição em jogos faz parte de uma versão futura.");

            return new SystemSnapshot
            {
                Hardware = inventory, Samples = samples, Applications = applications, DeviceProblems = devices, Events = events, Startup = Try("Inicialização", SystemProbe.Startup),
                PowerPlan = plan, PowerPlanName = planName, OnBattery = SystemProbe.OnBattery(), GameModeEnabled = SystemProbe.GameModeEnabled(),
                BackgroundRecordingEnabled = SystemProbe.BackgroundRecordingEnabled(), RebootPending = SystemProbe.RebootPending(),
                // Sem arquivo de paginação, o limite de memória comprometida é igual à RAM instalada.
                PageFileEnabled = memory is null ? null : memory.CommitLimit > memory.Total + 16L * 1024 * 1024,
                Unavailable = unavailable,
            };
        }, cancellation).ConfigureAwait(false);
    }

    private static T? Try<T>(string what, Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e)
        {
            LocalLog.Error($"{what}: leitura indisponível.", e);
            return null;
        }
    }
}
