using T9Boost.Core.Common;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Core.Cs2;

public enum FindingStatus
{
    Recommended,
    Experimental,
    AlreadyOptimized,
    Incompatible,
    NoBenefit,
    RequiresRestart,

    /// <summary>Precisa de atenção, mas quem resolve é o usuário: hardware, monitor ou refrigeração.</summary>
    Attention,
    Unavailable,
}

/// <param name="Action">Página do T9Boost, endereço ms-settings: ou steam: do que resolve; nulo quando não há o que fazer.</param>
/// <param name="Edit">Mudança que o próprio T9Boost aplica e desfaz.</param>
public sealed record Cs2Finding(string Id, string Title, string Detail, FindingStatus Status, string? Action = null, string? ActionLabel = null, SettingEdit? Edit = null);

/// <summary>Opções do Windows ligadas a jogos. Nulo significa que o Windows não informou.</summary>
public sealed record WindowsGaming
{
    public bool? GameMode { get; init; }
    public bool? Recording { get; init; }

    /// <summary>Agendamento de GPU acelerado por hardware. Nulo também quando a placa ou o driver não oferece.</summary>
    public bool? HardwareScheduling { get; init; }
    public bool? WindowedOptimizations { get; init; }
    public bool? VariableRefresh { get; init; }
    public bool? AutoHdr { get; init; }

    /// <summary>Preferência gravada para o cs2.exe: 0 automática, 1 economia, 2 alto desempenho.</summary>
    public int? GpuPreference { get; init; }
    public bool? FullscreenOptimizationsDisabled { get; init; }
    public PowerPlan Plan { get; init; } = PowerPlan.Unknown;
    public string? PlanName { get; init; }
    public bool? OnBattery { get; init; }

    /// <summary>Lê um item de listas como "VRROptimizeEnable=1;AutoHDREnable=0;", o formato em que o Windows guarda opções gráficas.</summary>
    public static int? Option(string? list, string name) =>
        list?.Split(';', StringSplitOptions.TrimEntries).Select(o => o.Split('=', 2)).FirstOrDefault(o => o.Length == 2 && o[0].Equals(name, StringComparison.OrdinalIgnoreCase)) is { } pair && int.TryParse(pair[1], out var value) ? value : null;
}

/// <summary>Conexão usada agora e a resposta do roteador. O caminho até o servidor da partida só o próprio jogo mede.</summary>
public sealed record NetworkReport
{
    public string? Adapter { get; init; }
    public bool IsWireless { get; init; }
    public long? LinkSpeed { get; init; }
    public double? AverageMs { get; init; }

    /// <summary>Diferença média entre uma resposta e a seguinte.</summary>
    public double? JitterMs { get; init; }
    public double? WorstMs { get; init; }
    public double? LossPercent { get; init; }

    /// <summary>Tráfego de todo o computador durante a medição, em bits por segundo.</summary>
    public double? DownloadRate { get; init; }
    public double? UploadRate { get; init; }

    /// <param name="replies">Tempo de cada resposta; nulo para cada pedido sem resposta.</param>
    public NetworkReport WithReplies(IReadOnlyList<double?> replies)
    {
        var received = replies.OfType<double>().ToList();
        // Alguns roteadores não respondem a este tipo de pedido: isso não é perda de pacotes.
        if (received.Count == 0) return this with { AverageMs = null, JitterMs = null, WorstMs = null, LossPercent = null };
        return this with
        {
            AverageMs = received.Average(), WorstMs = received.Max(), LossPercent = 100.0 * (replies.Count - received.Count) / replies.Count,
            JitterMs = received.Count < 2 ? null : received.Zip(received.Skip(1), (a, b) => Math.Abs(a - b)).Average(),
        };
    }
}

/// <summary>Transforma as leituras em recomendações. Só afirma o que foi lido e sempre diz como resolver.</summary>
public static class Cs2Advisor
{
    private const long Gb = 1024L * 1024 * 1024;

    /// <summary>Ação que pede ao usuário o executável do jogo.</summary>
    public const string ChooseGame = "cs2.exe";

    public static IReadOnlyList<Cs2Finding> Hardware(HardwareInventory hardware, LiveSample? now, Cs2Installation? game, VideoSettings video)
    {
        List<Cs2Finding> findings = [];
        if (now?.CpuTemperature is { } cpu && now.CpuLimit is { } limit)
            findings.Add(limit.Celsius - cpu <= FanMargin ? new("cpu-quente", $"Processador a {cpu:0} °C, perto do limite de {limit.Celsius:0} °C", "Quente assim ele reduz a própria velocidade. Resolva a refrigeração antes de otimizar: nenhum ajuste compensa isso.", FindingStatus.Attention, "CpuBoost", "Abrir CPU Boost")
                : new("cpu-quente", $"Processador a {cpu:0} °C", $"O limite deste modelo é {limit.Celsius:0} °C.", FindingStatus.AlreadyOptimized));
        else findings.Add(new("cpu-quente", "Temperatura do processador indisponível", "Sem ela o benchmark não consegue perceber perda de desempenho por calor.", FindingStatus.Unavailable, "CpuBoost", "Ativar leitura"));

        var monitor = hardware.Monitors.FirstOrDefault(m => m.IsPrimary) ?? hardware.Monitors.FirstOrDefault();
        if (monitor is { CurrentHz: > 0 })
        {
            if (monitor.MaximumHz >= monitor.CurrentHz + 10) findings.Add(new("monitor", $"Monitor a {monitor.CurrentHz} Hz, mas ele chega a {monitor.MaximumHz} Hz", "A Valve recomenda a maior taxa do monitor. A troca é feita na tela avançada do Windows.", FindingStatus.Recommended, "ms-settings:display-advanced", "Abrir no Windows"));
            else if (video is { Mode: DisplayMode.FullScreen, RefreshHz: { } hz } && hz < monitor.CurrentHz - 10) findings.Add(new("monitor", $"O jogo pede {hz:0} Hz e o monitor está a {monitor.CurrentHz} Hz", "Escolha a maior taxa em Configurações > Vídeo, dentro do jogo.", FindingStatus.Recommended));
            else findings.Add(new("monitor", $"Monitor a {monitor.CurrentHz} Hz", "Está na maior taxa que o Windows informa para esta resolução.", FindingStatus.AlreadyOptimized));
        }

        var modules = hardware.Memory;
        if (modules.Count > 0)
        {
            var total = Format.Bytes(modules.Sum(m => m.Capacity));
            if (modules.FirstOrDefault(m => m is { RatedMhz: > 0, ConfiguredMhz: > 0 } && m.ConfiguredMhz < m.RatedMhz * 0.95) is { } slow)
                findings.Add(new("memoria", $"Memória a {slow.ConfiguredMhz} MT/s; o módulo informa {slow.RatedMhz} MT/s", "O CS2 depende bastante da memória. O perfil XMP, DOCP ou EXPO fica na BIOS: siga o manual da sua placa-mãe. O T9Boost não altera a BIOS.", FindingStatus.Attention));
            else if (modules.Count == 1) findings.Add(new("memoria", $"Um único módulo de memória, de {total}", "Ele trabalha em canal simples, o que costuma reduzir o FPS do CS2. Um segundo módulo igual ativa o canal duplo.", FindingStatus.Attention));
            else findings.Add(new("memoria", $"{total} de memória em {modules.Count} módulos{(modules[0].ConfiguredMhz is { } speed ? $", a {speed} MT/s" : "")}", "Velocidade de acordo com o que os módulos informam. O Windows não diz em quais canais eles estão.", FindingStatus.AlreadyOptimized));
        }

        if (now?.Memory is { } memory && memory.Available < 4 * Gb) findings.Add(new("memoria-livre", $"Só {Format.Bytes(memory.Available)} de memória disponível", "Feche o que não for usar antes de jogar.", FindingStatus.Attention, "Memory", "Ver programas"));

        if (game is not null && Volume(hardware, game.Directory) is { } volume)
        {
            var hdd = hardware.Drives.Count > 0 && hardware.Drives.All(d => d.Kind == DriveKind.Hdd);
            if (hdd) findings.Add(new("disco", "O jogo está em um HD", "Mapas e texturas carregam mais devagar e podem causar travadas. Um SSD resolve.", FindingStatus.Attention));
            if (volume.Free < 20 * Gb) findings.Add(new("disco-livre", $"{Format.Bytes(volume.Free)} livres em {volume.Root}, onde o jogo está", "Atualizações e o cache de shaders precisam de espaço.", FindingStatus.Attention, "Cleaning", "Liberar espaço"));
            else if (!hdd) findings.Add(new("disco-livre", $"{Format.Bytes(volume.Free)} livres em {volume.Root}, onde o jogo está", "Espaço suficiente. O cache de shaders não é limpo pelo T9Boost: apagá-lo causa travadas até ser refeito.", FindingStatus.AlreadyOptimized));
        }

        if (hardware.Gpus.Any(g => !g.IsIntegrated) && hardware.Gpus.FirstOrDefault(g => g.DrivesPrimaryDisplay) is { IsIntegrated: true })
            findings.Add(new("cabo", "O monitor principal está ligado ao vídeo integrado", "Em um computador de mesa, ligue o cabo na placa de vídeo. Em notebooks isso pode ser normal.", FindingStatus.Attention));
        return findings;
    }

    public static IReadOnlyList<Cs2Finding> Game(Cs2Installation? game, VideoSettings video)
    {
        if (game is null) return [new("jogo", "Counter-Strike 2 não encontrado", "Se ele estiver instalado, aponte o cs2.exe.", FindingStatus.Unavailable, ChooseGame, "Apontar o cs2.exe")];
        List<Cs2Finding> findings = [];
        if (game.IsReady == false) findings.Add(new("jogo", "A Steam ainda está atualizando o jogo", "Espere terminar antes de medir.", FindingStatus.Attention));
        if (video.Values.Count == 0) findings.Add(new("video", "Configurações gráficas indisponíveis", "Abra o jogo uma vez com a sua conta da Steam para ele criar o arquivo.", FindingStatus.Unavailable));
        findings.AddRange(LaunchOptions.Questionable(game.LaunchOptions).Select(o => new Cs2Finding("inicio" + o.Name, $"Parâmetro {o.Name} nas opções de inicialização", $"Motivo para retirar: {o.Reason}. Abra as propriedades do jogo e apague só esse trecho.", FindingStatus.Recommended, "steam://gameproperties/730", "Abrir propriedades")));
        if (video.Is(VideoOptions.DynamicShadows, "0")) findings.Add(new("sombras", "Sombras dinâmicas só do sol", "O próprio jogo avisa que isso pode deixar você em desvantagem, principalmente em ambientes fechados. Os perfis do T9Boost voltam para Todas.", FindingStatus.Recommended));
        return findings;
    }

    /// <param name="frames">Última medição, usada para saber como o Windows leva os quadros à tela.</param>
    public static IReadOnlyList<Cs2Finding> Windows(WindowsGaming windows, HardwareInventory hardware, VideoSettings video, FrameMetrics? frames)
    {
        List<Cs2Finding> findings = [];
        findings.Add(windows.GameMode switch
        {
            false => new("modo-jogo", "Modo de Jogo desligado", "Ele prioriza o jogo e impede o Windows Update de instalar drivers durante a partida.", FindingStatus.Recommended, Edit: new(Cs2Target.Windows, SettingKeys.GameMode, "", "1")),
            true => new("modo-jogo", "Modo de Jogo ligado", "Nada a fazer.", FindingStatus.AlreadyOptimized), _ => new("modo-jogo", "Modo de Jogo", "O Windows não informou.", FindingStatus.Unavailable),
        });
        if (windows.Recording == true) findings.Add(new("gravacao", "O Windows grava o jogo o tempo todo em segundo plano", "Usa placa de vídeo, memória e disco. Desligue se não usa os replays do Xbox Game Bar.", FindingStatus.Recommended, Edit: new(Cs2Target.Windows, SettingKeys.Recording, "", "0")));
        else if (windows.Recording == false) findings.Add(new("gravacao", "Gravação em segundo plano desligada", "Nada a fazer.", FindingStatus.AlreadyOptimized));

        // O CS2 já entrega os quadros pelo caminho moderno: a medição comprova, e então a opção do Windows não tem o que melhorar.
        var flip = frames?.PresentMode?.Contains("Flip", StringComparison.OrdinalIgnoreCase);
        findings.Add(flip == true ? new("janela", "Otimizações para jogos em janela", $"Sem efeito aqui: o jogo já usa o caminho mais rápido até a tela ({frames!.PresentMode}).", FindingStatus.NoBenefit)
            : new("janela", $"Otimizações para jogos em janela{(windows.WindowedOptimizations is { } on ? on ? ": ligadas" : ": desligadas" : "")}", "Só valem para jogos que ainda usam o caminho antigo até a tela. Um benchmark mostra se é o caso.", windows.WindowedOptimizations == true ? FindingStatus.AlreadyOptimized : FindingStatus.Experimental, "ms-settings:display-advancedgraphics", "Abrir no Windows"));

        if (hardware.Gpus.Count > 1)
            findings.Add(windows.GpuPreference == 2 ? new("placa", "O jogo usa a placa de vídeo de alto desempenho", "Nada a fazer.", FindingStatus.AlreadyOptimized)
                : new("placa", "Escolha a placa de vídeo do jogo", "Há mais de uma placa. Adicione o cs2.exe na lista do Windows e marque Alto desempenho.", FindingStatus.Recommended, "ms-settings:display-advancedgraphics", "Abrir no Windows"));
        if (windows.HardwareScheduling is { } scheduling)
            findings.Add(new("agendamento", $"Agendamento de GPU por hardware {(scheduling ? "ligado" : "desligado")}", "O efeito muda com a placa e o driver. Para comparar, faça um benchmark, troque a opção, reinicie e faça outro.", FindingStatus.RequiresRestart, "ms-settings:display-advancedgraphics", "Abrir no Windows"));
        if (windows.FullscreenOptimizationsDisabled == true)
            findings.Add(new("tela-cheia", "Otimizações de tela inteira desligadas para o cs2.exe", "Alguém marcou essa opção na compatibilidade do arquivo. O padrão do Windows é ligado, e não há medição que justifique manter assim.", FindingStatus.Experimental));
        if (windows.AutoHdr == true) findings.Add(new("auto-hdr", "HDR automático ligado", "Ocupa um pouco a placa de vídeo e muda as cores do jogo. Só vale a pena em monitor HDR.", FindingStatus.Experimental, "ms-settings:display-hdr", "Abrir no Windows"));

        findings.Add(windows.Plan == PowerPlan.PowerSaver ? new("energia", "Plano de economia de energia em uso", "Ele segura a velocidade do processador durante o jogo.", FindingStatus.Recommended, "CpuBoost", "Abrir CPU Boost")
            : new("energia", $"Plano de energia: {windows.PlanName ?? "não informado"}", "O perfil de energia Jogos pode ser testado em Otimização inteligente.", FindingStatus.AlreadyOptimized));
        if (windows.OnBattery == true) findings.Add(new("bateria", "Notebook na bateria", "O desempenho fica reduzido. Ligue na tomada antes de jogar.", FindingStatus.Attention));

        if (video[VideoOptions.Reflex] is "1" or "2" && video.Is(VideoOptions.VSync, "1")) findings.Add(new("sincronia", "Sincronização vertical e Reflex ligados", "Com G-Sync, é a combinação recomendada pela Valve. O T9Boost não consegue ler se o G-Sync está ativo: confira no Painel de Controle da NVIDIA.", FindingStatus.AlreadyOptimized));
        else if (hardware.Gpus.Any(IsNvidia)) findings.Add(new("sincronia", "Tem um monitor G-Sync ou compatível?", "A Valve recomenda G-Sync, sincronização vertical e Reflex ligados juntos: a imagem mais lisa com a menor latência. Quem prefere o máximo de FPS deixa a sincronização desligada.", FindingStatus.Experimental));
        return findings;
    }

    public static IReadOnlyList<Cs2Finding> Network(NetworkReport report)
    {
        List<Cs2Finding> findings = [];
        if (report.Adapter is null) return [new("rede", "Sem conexão com a rede", "Nenhum adaptador conectado foi encontrado.", FindingStatus.Unavailable, "ms-settings:network", "Abrir no Windows")];
        findings.Add(report.IsWireless ? new("rede", $"Conexão sem fio: {report.Adapter}", "O Wi-Fi varia mais do que o cabo. Se puder, use cabo; se não, fique perto do roteador e na faixa de 5 ou 6 GHz.", FindingStatus.Recommended)
            : report.LinkSpeed is > 0 and < 1_000_000_000 ? new("rede", $"Cabo a {report.LinkSpeed / 1_000_000} Mb/s", "Suficiente para o CS2. Se a sua internet for mais rápida, troque o cabo ou confira a porta do roteador.", FindingStatus.AlreadyOptimized) : new("rede", "Conexão por cabo", "A melhor opção para jogar.", FindingStatus.AlreadyOptimized));
        if (report.LossPercent is not { } loss) findings.Add(new("roteador", "O roteador não respondeu à medição", "Alguns bloqueiam esse pedido. Não significa que há problema.", FindingStatus.Unavailable));
        else if (loss >= 1 || report.JitterMs > 5 || report.WorstMs > 50)
            findings.Add(new("roteador", $"Instabilidade até o roteador: {loss:0.#}% de perda, {report.JitterMs ?? 0:0.#} ms de variação e pico de {report.WorstMs:0} ms", "O problema está dentro de casa. Teste com cabo, aproxime o roteador ou reinicie-o.", FindingStatus.Attention));
        else findings.Add(new("roteador", $"Até o roteador: {report.AverageMs:0.#} ms, sem instabilidade", "Se houver problema de conexão na partida, ele está depois do roteador.", FindingStatus.AlreadyOptimized));
        if (report.DownloadRate + report.UploadRate > 10_000_000)
            findings.Add(new("trafego", $"A internet está em uso: {report.DownloadRate / 1_000_000:0} Mb/s de download e {report.UploadRate / 1_000_000:0} Mb/s de envio", "Pause downloads, atualizações e sincronização antes de jogar.", FindingStatus.Recommended, "ms-settings:datausage", "Ver uso por aplicativo"));
        findings.Add(new("servidor", "Ping até o servidor da partida", "Só o jogo mede. Em Configurações > Jogo > Telemetria, ligue o ping e os problemas de rede. FPS baixo e atraso do mouse são outra coisa: não vêm da internet.", FindingStatus.Unavailable));
        return findings;
    }

    public static bool IsNvidia(GpuInfo gpu) => gpu.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || gpu.Manufacturer?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true;

    private const double FanMargin = 8;

    private static VolumeInfo? Volume(HardwareInventory hardware, string directory) =>
        hardware.Volumes.Where(v => directory.StartsWith(v.Root, StringComparison.OrdinalIgnoreCase)).MaxBy(v => v.Root.Length);
}
