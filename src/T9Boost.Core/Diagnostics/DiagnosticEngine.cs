using T9Boost.Core.Common;

namespace T9Boost.Core.Diagnostics;

public enum Severity
{
    Information,
    Attention,
    Critical,
}

public enum Certainty
{
    /// <summary>Medido ou informado diretamente pelo Windows.</summary>
    Confirmed,

    /// <summary>Hipótese compatível com os dados; precisa de verificação. Não reduz a nota de saúde.</summary>
    Possible,
}

public sealed record Finding
{
    public required string Id { get; init; }
    public required string Area { get; init; }
    public required string Title { get; init; }
    public required Severity Severity { get; init; }
    public required Certainty Certainty { get; init; }
    public required string Evidence { get; init; }
    public required string Impact { get; init; }
    public required string Recommendation { get; init; }

    /// <summary>Pontos retirados da nota de saúde. Sempre zero para hipóteses e informações.</summary>
    public int Penalty { get; init; }

    /// <summary>Página do T9Boost ou atalho oficial do Windows (ms-settings:) que ajuda a resolver.</summary>
    public string? Action { get; init; }

    public string? ActionLabel { get; init; }
}

public sealed record DiagnosticReport(DateTime TakenUtc, int Score, IReadOnlyList<Finding> Findings, IReadOnlyList<string> Verified, IReadOnlyList<string> Unavailable)
{
    public string ScoreLabel => Score switch { >= 90 => "Excelente", >= 75 => "Bom", >= 50 => "Requer atenção", _ => "Crítico" };
}

/// <summary>
/// Regras de diagnóstico. Princípios: só penaliza o que foi confirmado, declara o que não pôde medir
/// e não trata utilização alta de um componente, sozinha, como prova de gargalo.
/// </summary>
public static class DiagnosticEngine
{
    private const long Gb = 1024L * 1024 * 1024;

    public static DiagnosticReport Evaluate(SystemSnapshot s, DateTime nowUtc)
    {
        var findings = new List<Finding>();
        var verified = new List<string>();

        void Check(string area, IEnumerable<Finding> results)
        {
            var list = results.ToList();
            findings.AddRange(list);
            if (list.All(f => f.Severity == Severity.Information)) verified.Add(area);
        }

        Check("Espaço em disco", Storage(s));
        Check("Saúde das unidades", Drives(s));
        if (s.Samples.Any(x => x.Memory is not null)) Check("Pressão de memória", MemoryPressure(s));
        Check("Configuração da memória", MemoryConfiguration(s));
        if (s.Samples.Any(x => x.CpuTemperature is not null || x.GpuTemperature is not null)) Check("Temperaturas", Temperatures(s));
        Check("Processos", Processes(s));
        Check("Energia", Power(s));
        Check("Monitor e placa de vídeo", Graphics(s));
        if (s.DeviceProblems is not null) Check("Dispositivos e drivers", Devices(s));
        if (s.Events is not null) Check("Estabilidade do Windows", Stability(s));
        if (s.Startup is not null || s.GameModeEnabled is not null) Check("Configurações do Windows", WindowsSettings(s));

        var ordered = findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Certainty).ThenByDescending(f => f.Penalty).ToList();
        var score = Math.Clamp(100 - findings.Sum(f => f.Penalty), 0, 100);
        return new(nowUtc, score, ordered, verified, s.Unavailable);
    }

    private static IEnumerable<Finding> Storage(SystemSnapshot s)
    {
        var roomier = s.Hardware.Volumes.MaxBy(v => v.Free);
        foreach (var v in s.Hardware.Volumes)
        {
            // Volumes pequenos (pendrives, partições auxiliares) não afetam o desempenho do Windows.
            if (!v.IsSystem && v.Total < 32 * Gb) continue;
            var critical = v.Free < 15 * Gb && v.FreePercent < 10;
            var attention = v.FreePercent < 10 || (v.IsSystem && v.Free < 30 * Gb && v.FreePercent < 20);
            if (!critical && !attention) continue;
            var elsewhere = roomier is not null && roomier.Root != v.Root && roomier.Free > 100 * Gb ? $" A unidade {roomier.Root} tem {Format.Bytes(roomier.Free)} livres e pode receber arquivos grandes." : "";
            yield return new Finding
            {
                Id = "storage." + v.Root, Area = "Armazenamento", Title = $"Pouco espaço livre em {v.Root}",
                Severity = critical ? Severity.Critical : Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = $"{Format.Bytes(v.Free)} livres de {Format.Bytes(v.Total)} ({v.FreePercent:0.#}%).",
                Impact = v.IsSystem
                    ? "O Windows precisa de espaço para atualizações, arquivo de paginação e caches. SSDs quase cheios também gravam mais devagar, o que pode causar travamentos."
                    : "SSDs quase cheios gravam mais devagar e aplicativos podem falhar ao salvar.",
                Recommendation = "Revise os arquivos antigos e o mapa de armazenamento." + elsewhere,
                Penalty = critical ? (v.IsSystem ? 25 : 12) : (v.IsSystem ? 10 : 4),
                Action = "OldFiles", ActionLabel = "Ver arquivos antigos",
            };
        }
    }

    private static IEnumerable<Finding> Drives(SystemSnapshot s)
    {
        foreach (var d in s.Hardware.Drives)
        {
            if (d.IsHealthy == false)
                yield return new Finding
                {
                    Id = "drive.health." + d.Name, Area = "Armazenamento", Title = $"{d.Name}: o Windows relata problema na unidade",
                    Severity = Severity.Critical, Certainty = Certainty.Confirmed, Evidence = $"Estado informado: {d.Health}.",
                    Impact = "Risco de perda de dados e lentidão.", Recommendation = "Faça backup dos arquivos importantes imediatamente e planeje a substituição da unidade.", Penalty = 40,
                };
            else if (d.WearPercent >= 90)
                yield return new Finding
                {
                    Id = "drive.wear." + d.Name, Area = "Armazenamento", Title = $"{d.Name}: vida útil próxima do fim",
                    Severity = Severity.Attention, Certainty = Certainty.Confirmed, Evidence = $"Desgaste informado pela unidade: {d.WearPercent}%.",
                    Impact = "Maior probabilidade de falha.", Recommendation = "Mantenha backup atualizado e planeje a troca.", Penalty = 15,
                };
        }

        if (s.Hardware.Volumes.FirstOrDefault(v => v.IsSystem) is not null && s.Hardware.Drives.Count > 0 && s.Hardware.Drives.All(d => d.Kind == DriveKind.Hdd))
            yield return new Finding
            {
                Id = "drive.hdd", Area = "Armazenamento", Title = "O Windows está instalado em um HD mecânico", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = "Nenhum SSD foi encontrado.", Impact = "Inicialização, aplicativos e carregamento de mapas ficam muito mais lentos.",
                Recommendation = "Um SSD é a melhoria de maior impacto para este computador.", Penalty = 10,
            };
    }

    private static IEnumerable<Finding> MemoryPressure(SystemSnapshot s)
    {
        var samples = s.Samples.Where(x => x.Memory is not null).ToList();
        var used = samples.Average(x => x.Memory!.UsedPercent);
        var commit = samples.Average(x => x.Memory!.CommitPercent);
        var available = (long)samples.Average(x => x.Memory!.Available);
        var pages = samples.Where(x => x.PagesInputPerSecond is not null).Select(x => x.PagesInputPerSecond!.Value).DefaultIfEmpty(0).Average();
        var top = string.Join(", ", s.Applications.OrderByDescending(a => a.PrivateBytes).Take(3).Select(a => $"{a.Name} ({Format.Bytes(a.PrivateBytes)})"));
        var evidence = $"{used:0}% da memória em uso, {Format.Bytes(available)} disponíveis e {pages:0} páginas/s lidas do disco durante a medição." + (top.Length > 0 ? $" Maiores consumidores: {top}." : "");

        // Memória alta sozinha é normal; vira problema quando falta memória disponível e o Windows passa a ler páginas do disco.
        if (used >= 90 && (pages >= 200 || available < Gb))
            yield return new Finding
            {
                Id = "memory.pressure", Area = "Memória", Title = "Falta de memória RAM", Severity = Severity.Critical, Certainty = Certainty.Confirmed, Evidence = evidence,
                Impact = "O Windows está usando o disco no lugar da RAM. Em jogos isso aparece como travamentos curtos e picos de frametime.",
                Recommendation = "Feche os aplicativos que não estiver usando antes de jogar. Se acontecer com frequência, mais memória é a solução real.", Penalty = 20,
                Action = "Memory", ActionLabel = "Ver consumo",
            };
        else if (used >= 80)
            yield return new Finding
            {
                Id = "memory.high", Area = "Memória", Title = "Pouca folga de memória RAM", Severity = Severity.Attention, Certainty = Certainty.Confirmed, Evidence = evidence,
                Impact = "Ainda não há paginação excessiva, mas abrir um jogo pesado agora pode causar travamentos.",
                Recommendation = "Antes de jogar, feche os maiores consumidores que não estiver usando.", Penalty = 8, Action = "Memory", ActionLabel = "Ver consumo",
            };

        if (commit >= 90)
            yield return new Finding
            {
                Id = "memory.commit", Area = "Memória", Title = "Memória virtual perto do limite", Severity = Severity.Critical, Certainty = Certainty.Confirmed,
                Evidence = $"{commit:0}% do limite de memória comprometida em uso.", Impact = "Aplicativos podem fechar sozinhos ao tentar reservar mais memória.",
                Recommendation = "Feche aplicativos e deixe o arquivo de paginação gerenciado pelo Windows.", Penalty = 15,
            };
        if (s.PageFileEnabled == false)
            yield return new Finding
            {
                Id = "memory.pagefile", Area = "Memória", Title = "Arquivo de paginação desativado", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = "O Windows não informou nenhum arquivo de paginação ativo.", Impact = "Jogos e aplicativos da Adobe podem fechar por falta de memória, mesmo com RAM livre.",
                Recommendation = "Reative o gerenciamento automático em Sistema > Configurações avançadas > Desempenho.", Penalty = 8,
            };
    }

    private static IEnumerable<Finding> MemoryConfiguration(SystemSnapshot s)
    {
        var modules = s.Hardware.Memory;
        if (modules.Count == 1)
            yield return new Finding
            {
                Id = "memory.channel", Area = "Memória", Title = "Um único módulo de memória", Severity = Severity.Attention, Certainty = Certainty.Possible,
                Evidence = $"Foi encontrado 1 módulo de {Format.Bytes(modules[0].Capacity)}.",
                Impact = "Com um só módulo a memória opera em canal simples. Jogos limitados pela CPU, como o CS2, costumam perder FPS e estabilidade nessa configuração.",
                Recommendation = "Confirme no manual da placa-mãe se há suporte a dois canais e considere um segundo módulo idêntico.",
            };

        var slow = modules.Where(m => m is { RatedMhz: > 0, ConfiguredMhz: > 0 } && m.ConfiguredMhz < m.RatedMhz * 0.95).ToList();
        if (slow.Count > 0)
            yield return new Finding
            {
                Id = "memory.xmp", Area = "Memória", Title = "Memória abaixo da frequência anunciada", Severity = Severity.Attention, Certainty = Certainty.Possible,
                Evidence = $"Configurada a {slow[0].ConfiguredMhz} MT/s; o módulo informa {slow[0].RatedMhz} MT/s.",
                Impact = "Em jogos limitados pela CPU, memória mais lenta reduz FPS e piora os 1% low.",
                Recommendation = "Verifique no manual da placa-mãe se o perfil XMP ou EXPO está ativado. O T9Boost não altera a BIOS.",
            };
    }

    private static IEnumerable<Finding> Temperatures(SystemSnapshot s)
    {
        foreach (var (name, id, limit, values) in new[]
                 {
                     ("processador", "cpu", 95.0, s.Samples.Where(x => x.CpuTemperature is not null).Select(x => x.CpuTemperature!.Value).ToList()),
                     ("placa de vídeo", "gpu", 87.0, s.Samples.Where(x => x.GpuTemperature is not null).Select(x => x.GpuTemperature!.Value).ToList()),
                 })
        {
            if (values.Count == 0 || values.Average() < limit) continue;
            yield return new Finding
            {
                Id = "temperature." + id, Area = "Temperatura", Title = $"Temperatura elevada: {name}", Severity = Severity.Critical, Certainty = Certainty.Confirmed,
                Evidence = $"Média de {values.Average():0} °C durante a medição (referência: {limit:0} °C).",
                Impact = "Perto desse limite o componente reduz a própria frequência para se proteger, causando quedas de FPS.",
                Recommendation = "Verifique poeira, ventoinhas, fluxo de ar e pasta térmica.", Penalty = 15, Action = "Hardware", ActionLabel = "Ver sensores",
            };
        }
    }

    private static IEnumerable<Finding> Processes(SystemSnapshot s)
    {
        foreach (var app in s.Applications.Where(a => a.CpuPercent >= 25).OrderByDescending(a => a.CpuPercent).Take(3))
            yield return new Finding
            {
                Id = "process.cpu." + app.Name, Area = "Processos", Title = $"{app.Name} está usando muito o processador", Severity = Severity.Information, Certainty = Certainty.Possible,
                Evidence = $"{app.CpuPercent:0}% da CPU durante a medição, em {Format.Plural(app.Processes, "processo", "processos")}.",
                Impact = "Pode ser uma tarefa legítima e temporária. Durante um jogo, disputaria processamento com ele.",
                Recommendation = "Se não reconhecer a atividade ou ela persistir, feche o aplicativo antes de jogar.",
            };
    }

    private static IEnumerable<Finding> Power(SystemSnapshot s)
    {
        if (s.PowerPlan == PowerPlan.PowerSaver)
            yield return new Finding
            {
                Id = "power.saver", Area = "Energia", Title = "Plano de economia de energia ativo", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = $"Plano atual: {s.PowerPlanName}.", Impact = "O processador é mantido em frequências mais baixas, reduzindo FPS e resposta.",
                Recommendation = "Selecione Equilibrado ou Alto desempenho nas configurações de energia.", Penalty = 8,
                Action = "ms-settings:powersleep", ActionLabel = "Abrir energia",
            };
        if (s.OnBattery == true)
            yield return new Finding
            {
                Id = "power.battery", Area = "Energia", Title = "Notebook usando a bateria", Severity = Severity.Information, Certainty = Certainty.Confirmed,
                Evidence = "O carregador não está conectado.", Impact = "CPU e GPU operam com limite de energia reduzido.", Recommendation = "Conecte o carregador antes de jogar.",
            };
    }

    private static IEnumerable<Finding> Graphics(SystemSnapshot s)
    {
        foreach (var m in s.Hardware.Monitors.Where(m => m.CurrentHz > 0 && m.MaximumHz >= m.CurrentHz + 10))
            yield return new Finding
            {
                Id = "monitor.hz." + m.Name, Area = "Monitor", Title = $"{m.Name} abaixo da taxa máxima", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = $"Em uso: {m.CurrentHz} Hz. O Windows informa suporte a {m.MaximumHz} Hz em {m.Width}×{m.Height}.",
                Impact = "O movimento fica menos fluido e a latência percebida aumenta, mesmo com FPS alto.",
                Recommendation = "Ajuste em Configurações > Sistema > Tela > Tela avançada.", Penalty = 5, Action = "ms-settings:display-advanced", ActionLabel = "Abrir tela avançada",
            };

        if (s.Hardware.Gpus.Any(g => g.Name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase)))
            yield return new Finding
            {
                Id = "gpu.basic", Area = "Placa de vídeo", Title = "Driver básico de vídeo em uso", Severity = Severity.Critical, Certainty = Certainty.Confirmed,
                Evidence = "O Windows está usando o Microsoft Basic Display Adapter.", Impact = "Sem o driver do fabricante não há aceleração 3D adequada.",
                Recommendation = "Instale o driver pelo Windows Update ou pelo site oficial da NVIDIA, AMD ou Intel.", Penalty = 25, Action = "ms-settings:windowsupdate", ActionLabel = "Abrir Windows Update",
            };

        if (s.Hardware.Gpus.Any(g => !g.IsIntegrated) && s.Hardware.Gpus.FirstOrDefault(g => g.DrivesPrimaryDisplay) is { IsIntegrated: true } integrated)
            yield return new Finding
            {
                Id = "gpu.integrated-display", Area = "Placa de vídeo", Title = "Monitor ligado ao vídeo integrado", Severity = Severity.Attention, Certainty = Certainty.Possible,
                Evidence = $"A tela principal está conectada a {integrated.Name}, mas há uma placa dedicada: {s.Hardware.Gpus.First(g => !g.IsIntegrated).Name}.",
                Impact = "Em desktops isso reduz bastante o FPS. Em notebooks costuma ser normal.",
                Recommendation = "Em um desktop, conecte o cabo do monitor na placa de vídeo, e não na placa-mãe.",
            };
    }

    private static IEnumerable<Finding> Devices(SystemSnapshot s)
    {
        foreach (var d in s.DeviceProblems!.Take(5))
            yield return new Finding
            {
                Id = "device." + d.Name, Area = "Drivers", Title = $"Dispositivo com problema: {d.Name}", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = $"Código {d.ErrorCode} no Gerenciador de Dispositivos.", Impact = "O dispositivo pode não funcionar ou causar instabilidade.",
                Recommendation = "Procure o driver no Windows Update ou no site oficial do fabricante.", Penalty = 4, Action = "devmgmt.msc", ActionLabel = "Abrir Gerenciador de Dispositivos",
            };
    }

    private static IEnumerable<Finding> Stability(SystemSnapshot s)
    {
        foreach (var e in s.Events!)
        {
            var finding = e.Kind switch
            {
                "BugCheck" => ("Telas azuis recentes", Severity.Critical, 20, "Falhas graves indicam driver, memória ou hardware instável.", "Verifique drivers recentes e remova overclocks. Se persistir, teste a memória RAM."),
                "WHEA" => ("Erros de hardware registrados", Severity.Critical, 15, "O próprio hardware relatou erros. Causas comuns são overclock, XMP instável ou componente com defeito.", "Volte a BIOS às configurações padrão e observe se os erros param."),
                "Disk" => ("Erros de leitura ou gravação em disco", Severity.Critical, 15, "Pode haver travamentos e perda de dados.", "Faça backup, verifique o cabo da unidade e a saúde do disco."),
                "DisplayDriver" => ("O driver de vídeo parou de responder", Severity.Attention, 8, "Causa congelamentos e quedas em jogos.", "Atualize o driver pelo site oficial e remova overclock da placa de vídeo."),
                "KernelPower" when e.Count >= 3 => ("Desligamentos inesperados", Severity.Attention, 8, "O computador desligou ou reiniciou sem encerrar o Windows corretamente.", "Se não foram quedas de energia, verifique fonte e temperaturas."),
                _ => default,
            };
            if (finding.Item1 is null) continue;
            yield return new Finding
            {
                Id = "event." + e.Kind, Area = "Estabilidade", Title = finding.Item1, Severity = finding.Item2, Certainty = Certainty.Confirmed,
                Evidence = $"{Format.Plural(e.Count, "ocorrência", "ocorrências")} nos últimos 30 dias; a mais recente em {Format.DateTime(e.LastUtc)}.",
                Impact = finding.Item4, Recommendation = finding.Item5, Penalty = finding.Item3, Action = "eventvwr.msc", ActionLabel = "Abrir Visualizador de Eventos",
            };
        }
    }

    private static IEnumerable<Finding> WindowsSettings(SystemSnapshot s)
    {
        if (s.Startup?.Where(e => e.Enabled).ToList() is { Count: >= 8 } startup)
            yield return new Finding
            {
                Id = "startup.many", Area = "Inicialização", Title = $"{startup.Count} aplicativos iniciam com o Windows", Severity = Severity.Information, Certainty = Certainty.Confirmed,
                Evidence = string.Join(", ", startup.Take(12).Select(e => e.Name)) + (startup.Count > 12 ? "..." : "."),
                Impact = "Cada um ocupa memória desde a inicialização, mesmo sem ser usado.", Recommendation = "Desative os que não precisa ter abertos sempre.",
                Action = "ms-settings:startupapps", ActionLabel = "Abrir Inicialização",
            };
        if (s.GameModeEnabled == false)
            yield return new Finding
            {
                Id = "windows.gamemode", Area = "Jogos", Title = "Modo de Jogo desativado", Severity = Severity.Information, Certainty = Certainty.Confirmed,
                Evidence = "A configuração do Windows está desligada.", Impact = "O Modo de Jogo evita que o Windows Update instale drivers e reinicie durante partidas, e prioriza o jogo.",
                Recommendation = "Ative em Configurações > Jogos > Modo de Jogo.", Action = "ms-settings:gaming-gamemode", ActionLabel = "Abrir Modo de Jogo",
            };
        if (s.BackgroundRecordingEnabled == true)
            yield return new Finding
            {
                Id = "windows.recording", Area = "Jogos", Title = "Gravação em segundo plano ativada", Severity = Severity.Attention, Certainty = Certainty.Confirmed,
                Evidence = "A opção \"Gravar o que aconteceu\" está ligada.", Impact = "O Windows grava a tela continuamente durante o jogo, consumindo GPU, memória e disco.",
                Recommendation = "Desative em Configurações > Jogos > Capturas, se não usar.", Penalty = 4, Action = "ms-settings:gaming-gamedvr", ActionLabel = "Abrir Capturas",
            };
        if (s.RebootPending == true)
            yield return new Finding
            {
                Id = "windows.reboot", Area = "Windows", Title = "Reinicialização pendente", Severity = Severity.Information, Certainty = Certainty.Confirmed,
                Evidence = "O Windows aguarda uma reinicialização para concluir atualizações.", Impact = "Correções ainda não estão ativas.", Recommendation = "Reinicie quando for conveniente.",
            };
    }
}
