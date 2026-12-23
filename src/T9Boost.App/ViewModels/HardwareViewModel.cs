using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Windows;

namespace T9Boost.App.ViewModels;

public sealed record HardwareCard(string Title, string Glyph, string Name, IReadOnlyList<DialogLine> Lines);

public sealed partial class HardwareViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private const string Missing = "Não disponível";
    private HardwareInventory? _hardware;
    private IReadOnlyList<DriveHealth> _health = [];

    [ObservableProperty] private IReadOnlyList<HardwareCard> _cards = [];
    [ObservableProperty] private IReadOnlyList<DialogLine> _live = [];
    [ObservableProperty] private IReadOnlyList<double> _threads = [];

    public override void OnShown()
    {
        Services.Feed.Subscribe(OnSample);
        if (_hardware is null) _ = Refresh();
    }

    public override void OnHidden() => Services.Feed.Unsubscribe(OnSample);

    [RelayCommand]
    private Task Refresh() => RunAsync("Identificando componentes", async _ =>
    {
        _hardware = await Services.Hardware.ReadAsync();
        Build();
    });

    [RelayCommand]
    private Task ReadSmart() => RunAsync("Aguardando autorização do Windows", async cancellation =>
    {
        var messages = await Services.Elevated.RunAsync(ElevatedOperation.DriveHealth, [], simulate: false, null, cancellation);
        if (messages.FirstOrDefault(m => m.Error is not null)?.Error is { } error)
        {
            Ui.Notify(error, NoticeKind.Error);
            return;
        }

        _health = messages.SelectMany(m => m.Drives ?? []).ToList();
        Build();
        Ui.Notify(_health.Any(h => h.WearPercent is not null || h.TemperatureCelsius is not null || h.PowerOnHours is not null) ? "Dados SMART lidos." : "Os discos não informaram dados SMART ao Windows.",
            _health.Count > 0 ? NoticeKind.Success : NoticeKind.Warning);
    });

    private void OnSample(LiveSample s)
    {
        Threads = s.CpuThreads;
        static string Unit(double? value, string unit, string format = "0") => value is { } v ? $"{v.ToString(format, Format.Culture)} {unit}" : Missing;
        Live =
        [
            new("Uso do processador", s.CpuPercent is { } c ? Format.Percent(c) : Missing), new("Frequência do processador", Unit(s.CpuMhz / 1000, "GHz", "0.00")),
            new("Temperatura do processador", Unit(s.CpuTemperature, "°C")), new("Uso da placa de vídeo", s.GpuPercent is { } g ? Format.Percent(g) : Missing),
            new("Temperatura da placa de vídeo", Unit(s.GpuTemperature, "°C")), new("Frequência da placa de vídeo", Unit(s.GpuMhz, "MHz")),
            new("Frequência da VRAM", Unit(s.GpuMemoryMhz, "MHz")), new("Consumo da placa de vídeo", Unit(s.GpuWatts, "W")),
            new("VRAM em uso", s.GpuMemoryUsedBytes is { } u ? $"{Format.Bytes((long)u)}{(s.GpuMemoryTotalBytes is { } t ? $" de {Format.Bytes((long)t)}" : "")}" : Missing), new("Ventoinha da placa de vídeo", Unit(s.GpuFanRpm, "RPM")),
        ];
    }

    private void Build()
    {
        if (_hardware is not { } h) return;
        var cards = new List<HardwareCard>
        {
            new("Processador", "\uE950", h.Cpu?.Name ?? Missing, h.Cpu is not { } c ? [] :
                [new("Fabricante", c.Manufacturer), new("Núcleos e threads", $"{c.Cores} núcleos, {c.Threads} threads"), new("Frequência nominal", c.MaxMhz is { } m ? $"{(m / 1000.0).ToString("0.00", Format.Culture)} GHz" : Missing), new("Soquete", c.Socket ?? Missing)]),
        };
        cards.AddRange(h.Gpus.Select(g => new HardwareCard("Placa de vídeo", "\uE7F4", g.Name,
            [new("Fabricante", g.Manufacturer ?? Missing), new("Tipo", g.IsIntegrated ? "Integrada" : g.VideoMemory is null ? Missing : "Dedicada"), new("Memória", g.VideoMemory is { } v ? Format.Bytes(v) : Missing), new("Driver", g.DriverVersion ?? Missing), new("Data do driver", Format.Date(g.DriverDate)), new("Monitor principal", g.DrivesPrimaryDisplay ? "Conectado a esta placa" : "Em outra placa")])));
        cards.Add(new("Memória", "\uE964", h.Memory.Count == 0 ? Missing : $"{Format.Bytes(h.Memory.Sum(m => m.Capacity))} em {Format.Plural(h.Memory.Count, "módulo", "módulos")}{(h.MemorySlots is { } slots ? $" de {slots} slots" : "")}",
            [.. h.Memory.Select(m => new DialogLine(m.Slot ?? "Módulo", $"{Format.Bytes(m.Capacity)} {m.Type} {(m.ConfiguredMhz is { } mhz ? $"a {mhz} MT/s" : "")}{(m.RatedMhz is { } rated && rated != m.ConfiguredMhz ? $" (nominal {rated})" : "")}  ·  {m.Manufacturer} {m.PartNumber}".Trim()))]));
        cards.Add(new("Placa-mãe e firmware", "\uE9D9", $"{h.Motherboard.Manufacturer} {h.Motherboard.Model}".Trim() is { Length: > 0 } board ? board : Missing,
            [new("Fabricante do firmware", h.Motherboard.BiosVendor ?? Missing), new("Versão", h.Motherboard.BiosVersion ?? Missing), new("Data", Format.Date(h.Motherboard.BiosDate)), new("Modo", h.Motherboard.Uefi switch { true => "UEFI", false => "Legado", null => Missing }), new("Secure Boot", h.Motherboard.SecureBoot switch { true => "Ativado", false => "Desativado", null => Missing })]));
        foreach (var d in h.Drives)
        {
            var smart = _health.FirstOrDefault(x => x.Serial is not null && x.Serial == d.Serial) ?? _health.FirstOrDefault(x => x.Name == d.Name);
            const string needs = "Requer \"Ler SMART\"";
            var missing = smart is null ? needs : Missing;
            cards.Add(new(d.Kind switch { DriveKind.Ssd => "SSD", DriveKind.Hdd => "HD", _ => "Disco" }, "\uEDA2", d.Name,
                [new("Capacidade", Format.Bytes(d.Size)), new("Conexão", d.Bus ?? Missing), new("Firmware", d.Firmware ?? Missing), new("Condição informada pelo Windows", d.Health ?? Missing),
                 new("Desgaste", (d.WearPercent ?? smart?.WearPercent) is { } w ? $"{w}%" : missing), new("Temperatura", (d.TemperatureCelsius ?? smart?.TemperatureCelsius) is { } t ? $"{t} °C" : missing), new("Horas ligado", (d.PowerOnHours ?? smart?.PowerOnHours) is { } p ? $"{Format.Count(p)} h" : missing)]));
        }

        cards.AddRange(h.Monitors.Select(m => new HardwareCard("Monitor", "\uE7F8", m.Name, [new("Resolução", $"{m.Width}×{m.Height}"), new("Taxa atual", m.CurrentHz > 0 ? $"{m.CurrentHz} Hz" : Missing), new("Taxa máxima nesta resolução", m.MaximumHz > 0 ? $"{m.MaximumHz} Hz" : Missing), new("Principal", m.IsPrimary ? "Sim" : "Não"), new("Ligado a", m.Adapter ?? Missing)])));
        var w32 = h.Windows;
        cards.Add(new("Windows", "\uE782", $"{w32.Edition} {w32.DisplayVersion}", [new("Compilação", $"{w32.Build}.{w32.Revision}"), new("Arquitetura", w32.Architecture), new("Instalado em", Format.Date(w32.InstalledUtc)), new("Ligado desde", Format.DateTime(w32.BootedUtc))]));
        Cards = cards;
    }
}
