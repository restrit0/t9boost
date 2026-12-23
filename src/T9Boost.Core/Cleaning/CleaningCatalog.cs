namespace T9Boost.Core.Cleaning;

public enum CleaningGroup
{
    Windows,
    Applications,
    Development,
    RecycleBin,
}

public enum CleaningRisk
{
    /// <summary>Descartável por definição: o Windows ou o aplicativo recria quando precisar.</summary>
    Safe,

    /// <summary>Seguro, mas com um custo (novo download, perda de um diagnóstico). Nunca vem marcado.</summary>
    Optional,
}

public enum CleaningMethod
{
    Files,
    RecycleBin,

    /// <summary>DISM /StartComponentCleanup, o mecanismo oficial para resíduos de atualizações.</summary>
    ComponentStore,
}

/// <summary>Uma pasta de descartáveis. Só arquivos dentro dela, mais antigos que a idade mínima, podem ser removidos.</summary>
public sealed record CleaningTarget(string Directory, TimeSpan MinimumAge, string Pattern = "*", bool Recursive = true);

public sealed record CleaningRule
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required CleaningGroup Group { get; init; }
    public CleaningRisk Risk { get; init; } = CleaningRisk.Safe;
    public CleaningMethod Method { get; init; } = CleaningMethod.Files;
    public bool RequiresElevation { get; init; }

    /// <summary>Processos que precisam estar fechados. O T9Boost nunca os encerra: a regra apenas é pulada.</summary>
    public IReadOnlyList<string> BlockingProcesses { get; init; } = [];

    /// <summary>Como chamar esses processos na mensagem ao usuário. Sem valor, usa o nome da regra.</summary>
    public string? BlockingName { get; init; }

    /// <summary>Pastas-alvo. "*" em um segmento significa "qualquer pasta", usado para perfis de navegador.</summary>
    public Func<CleaningEnvironment, IEnumerable<CleaningTarget>> Targets { get; init; } = _ => [];

    public bool EnabledByDefault => Risk == CleaningRisk.Safe;
}

public sealed record CleaningEnvironment(string WindowsDirectory, string ProgramData, string LocalAppData, string RoamingAppData, string TempDirectory, string SystemDrive);

/// <summary>
/// Lista fechada de regras. Não existe limpeza "genérica": cada pasta está aqui por um motivo documentado em docs/REGRAS-DE-LIMPEZA.md.
/// Caches de shaders (DirectX, NVIDIA, AMD, Steam) estão deliberadamente ausentes: apagá-los causa travamentos até serem recriados.
/// </summary>
public static class CleaningCatalog
{
    private static readonly TimeSpan ThreeDays = TimeSpan.FromDays(3);
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly TimeSpan Month = TimeSpan.FromDays(30);

    private static readonly string[] ChromiumCaches = [@"Cache\Cache_Data", "Code Cache", "GPUCache"];

    public static IReadOnlyList<CleaningRule> All { get; } =
    [
        new()
        {
            Id = "user.temp", Group = CleaningGroup.Windows, Name = "Temporários do usuário",
            Description = "Arquivos da pasta TEMP sem alterações há mais de 3 dias. Arquivos em uso são ignorados.",
            Targets = e => [new(e.TempDirectory, ThreeDays)],
        },
        new()
        {
            Id = "windows.temp", Group = CleaningGroup.Windows, Name = "Temporários do Windows", RequiresElevation = true,
            Description = "Conteúdo de Windows\\Temp sem alterações há mais de 3 dias.",
            Targets = e => [new(Path.Combine(e.WindowsDirectory, "Temp"), ThreeDays)],
        },
        new()
        {
            Id = "user.reports", Group = CleaningGroup.Windows, Name = "Relatórios de erros antigos",
            Description = "Relatórios de falhas de aplicativos com mais de 7 dias, já processados pelo Windows.",
            Targets = e =>
            [
                new(Path.Combine(e.LocalAppData, "CrashDumps"), Week),
                new(Path.Combine(e.LocalAppData, "Microsoft", "Windows", "WER", "ReportArchive"), Week),
                new(Path.Combine(e.LocalAppData, "Microsoft", "Windows", "WER", "ReportQueue"), Week),
            ],
        },
        new()
        {
            Id = "windows.reports", Group = CleaningGroup.Windows, Name = "Relatórios de erros do sistema", RequiresElevation = true,
            Description = "Relatórios de falhas do Windows com mais de 7 dias.",
            Targets = e =>
            [
                new(Path.Combine(e.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive"), Week),
                new(Path.Combine(e.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"), Week),
            ],
        },
        new()
        {
            Id = "windows.dumps", Group = CleaningGroup.Windows, Name = "Despejos de memória de falhas", RequiresElevation = true, Risk = CleaningRisk.Optional,
            Description = "Arquivos de telas azuis com mais de 30 dias. Podem ocupar vários GB, mas ajudam a investigar falhas recorrentes.",
            Targets = e =>
            [
                new(e.WindowsDirectory, Month, "MEMORY.DMP", Recursive: false),
                new(Path.Combine(e.WindowsDirectory, "Minidump"), Month, "*.dmp"),
                new(Path.Combine(e.WindowsDirectory, "LiveKernelReports"), Month, "*.dmp"),
            ],
        },
        new()
        {
            Id = "windows.components", Group = CleaningGroup.Windows, Name = "Componentes substituídos por atualizações", RequiresElevation = true,
            Risk = CleaningRisk.Optional, Method = CleaningMethod.ComponentStore,
            Description = "Executa o DISM, ferramenta oficial da Microsoft, para remover versões antigas de componentes. Pode levar vários minutos e o ganho só é conhecido ao final.",
        },
        new()
        {
            Id = "user.webcache", Group = CleaningGroup.Windows, Name = "Cache de internet do Windows",
            Description = "Arquivos baixados por componentes do Windows com mais de 7 dias. Não inclui cookies.",
            Targets = e => [new(Path.Combine(e.LocalAppData, "Microsoft", "Windows", "INetCache"), Week)],
        },
        new()
        {
            Id = "user.thumbnails", Group = CleaningGroup.Windows, Name = "Cache de miniaturas", Risk = CleaningRisk.Optional,
            Description = "Miniaturas do Explorador. São recriadas sob demanda, deixando as pastas mais lentas na primeira abertura.",
            Targets = e => [new(Path.Combine(e.LocalAppData, "Microsoft", "Windows", "Explorer"), TimeSpan.Zero, "thumbcache_*.db", Recursive: false)],
        },
        new()
        {
            Id = "bin.empty", Group = CleaningGroup.RecycleBin, Name = "Esvaziar a Lixeira", Risk = CleaningRisk.Optional, Method = CleaningMethod.RecycleBin,
            Description = "Exclui definitivamente tudo o que está na Lixeira de todas as unidades. Não pode ser desfeito.",
        },
        Chromium("app.chrome", "Google Chrome", ["chrome"], e => Path.Combine(e.LocalAppData, "Google", "Chrome", "User Data")),
        Chromium("app.edge", "Microsoft Edge", ["msedge"], e => Path.Combine(e.LocalAppData, "Microsoft", "Edge", "User Data")),
        Chromium("app.brave", "Brave", ["brave"], e => Path.Combine(e.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data")),
        new()
        {
            Id = "app.firefox", Group = CleaningGroup.Applications, Name = "Firefox", BlockingProcesses = ["firefox"],
            Description = "Somente o cache de páginas. Senhas, cookies, sessões, histórico, favoritos e extensões são preservados.",
            Targets = e => [new(Path.Combine(e.LocalAppData, "Mozilla", "Firefox", "Profiles", "*", "cache2", "entries"), TimeSpan.Zero)],
        },
        Electron("app.discord", "Discord", ["Discord"], e => Path.Combine(e.RoamingAppData, "discord")),
        Electron("app.claude", "Claude", ["claude"], e => Path.Combine(e.RoamingAppData, "Claude")),
        Electron("dev.vscode", "Visual Studio Code", ["Code"], e => Path.Combine(e.RoamingAppData, "Code"), CleaningGroup.Development),
        Electron("dev.githubdesktop", "GitHub Desktop", ["GitHubDesktop"], e => Path.Combine(e.RoamingAppData, "GitHub Desktop"), CleaningGroup.Development),
        new()
        {
            Id = "app.spotify", Group = CleaningGroup.Applications, Name = "Spotify", BlockingProcesses = ["Spotify"],
            Description = "Somente o cache da interface. Músicas baixadas para ouvir offline não são tocadas.",
            Targets = e => ChromiumCaches.Select(c => new CleaningTarget(Combine(e.LocalAppData, "Spotify", "Browser", c), TimeSpan.Zero)),
        },
        new()
        {
            Id = "app.adobe.media", Group = CleaningGroup.Applications, Name = "Cache de mídia da Adobe", Risk = CleaningRisk.Optional,
            BlockingName = "Premiere, o After Effects, o Media Encoder e o Audition",
            BlockingProcesses = ["Adobe Premiere Pro", "AfterFX", "Adobe Media Encoder", "Adobe Audition"],
            Description = "Arquivos de aceleração do Premiere, After Effects e Media Encoder criados há mais de 30 dias. Projetos não são alterados; mídias antigas serão reprocessadas ao abrir.",
            Targets = e =>
            [
                new(Path.Combine(e.RoamingAppData, "Adobe", "Common", "Media Cache Files"), Month),
                new(Path.Combine(e.RoamingAppData, "Adobe", "Common", "Peak Files"), Month),
            ],
        },
        new()
        {
            Id = "app.adobe.installers", Group = CleaningGroup.Applications, Name = "Instaladores temporários da Adobe", Risk = CleaningRisk.Optional,
            BlockingProcesses = ["Adobe Installer", "Set-up"], BlockingName = "instalador da Adobe",
            Description = "Pasta adobeTemp, na raiz do disco do Windows: sobras de instalações e atualizações da Creative Cloud com mais de 7 dias. Os programas instalados não são alterados; a Creative Cloud pode pedir login novamente.",
            Targets = e => [new(Path.Combine(e.SystemDrive, "adobeTemp"), Week)],
        },
        new()
        {
            Id = "dev.npm", Group = CleaningGroup.Development, Name = "Cache do npm", Risk = CleaningRisk.Optional, BlockingProcesses = ["node"],
            Description = "Pacotes baixados há mais de 30 dias. Projetos e node_modules não são tocados; pacotes serão baixados novamente quando necessário.",
            Targets = e => [new(Path.Combine(e.LocalAppData, "npm-cache", "_cacache", "content-v2"), Month)],
        },
    ];

    public static CleaningRule? Find(string id) => All.FirstOrDefault(r => r.Id == id);

    private static CleaningRule Chromium(string id, string name, string[] processes, Func<CleaningEnvironment, string> userData) => new()
    {
        Id = id, Name = name, Group = CleaningGroup.Applications, BlockingProcesses = processes,
        Description = "Somente o cache de páginas. Senhas, cookies, sessões, histórico, favoritos e extensões são preservados.",
        Targets = e => from profile in new[] { "Default", "Profile *" }
                       from cache in ChromiumCaches
                       select new CleaningTarget(Combine(userData(e), profile, cache), TimeSpan.Zero),
    };

    private static CleaningRule Electron(string id, string name, string[] processes, Func<CleaningEnvironment, string> root, CleaningGroup group = CleaningGroup.Applications) => new()
    {
        Id = id, Name = name, Group = group, BlockingProcesses = processes,
        Description = "Somente caches descartáveis do aplicativo. Login, configurações e dados locais são preservados.",
        Targets = e => ChromiumCaches.Select(c => new CleaningTarget(Combine(root(e), c), TimeSpan.Zero)),
    };

    private static string Combine(params string[] parts) => Path.Combine(parts).Replace('\\', Path.DirectorySeparatorChar);
}
