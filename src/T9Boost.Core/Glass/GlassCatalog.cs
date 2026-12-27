namespace T9Boost.Core.Glass;

public enum GlassLevel
{
    Light,
    Balanced,
    Intense,
}

/// <summary>Partes do Windows que podem receber o efeito. Nenhum outro programa é alcançado.</summary>
public enum GlassPart
{
    Explorer,
    Taskbar,
    StartMenu,
    Notifications,
    QuickSettings,
    ContextMenus,
}

/// <summary>Preferências do Windows Glass.</summary>
public sealed record GlassSettings
{
    public bool Enabled { get; init; }
    public GlassLevel Level { get; init; } = GlassLevel.Light;
    public IReadOnlyList<GlassPart> Parts { get; init; } = Enum.GetValues<GlassPart>();
    public bool SuspendInGames { get; init; } = true;

    /// <summary>A pasta amarela comum com o desenho do T9Boost, quando os ícones estão trocados. Acompanha o efeito: desliga junto com ele.</summary>
    public bool FolderIcons { get; init; }

    /// <summary>Forma da barra de tarefas, quando ela está entre os componentes.</summary>
    public DockSettings Dock { get; init; } = new();
}

/// <summary>Módulo do Windhawk em versão fixa. Os hashes são conferidos porque os módulos não têm assinatura digital.</summary>
/// <param name="Processes">Processos do Windows em que o módulo atua, iguais aos declarados pelo autor.</param>
public sealed record GlassModule(string Id, string Version, IReadOnlyList<string> Processes, IReadOnlyList<GlassPart> Parts, string Sha256X64, string Sha256Arm64)
{
    public Uri Address(bool arm64) => new($"https://mods.windhawk.net/mods/{Id}/{Version}_{(arm64 ? "arm64" : "64")}.dll");
    public string Sha256(bool arm64) => arm64 ? Sha256Arm64 : Sha256X64;

    /// <summary>Ajuste do T9Boost sobre o arquivo original, feito só depois de conferi-lo.</summary>
    public GlassModuleEdit? Edit { get; init; }

    /// <summary>Nome local, no formato do próprio Windhawk: identificação, versão e um número.</summary>
    public string FileName => $"{Id}_{Version}{(Edit is null ? "" : "-t9")}{OwnSuffix}";
    private const string OwnSuffix = "_900001.dll";

    /// <summary>Se o usuário reinstalar o módulo pelo Windhawk, o nome do arquivo muda e ele passa a ser do usuário.</summary>
    public static bool IsOurs(string? fileName) => fileName?.EndsWith(OwnSuffix, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>
/// Troca a primeira letra de nomes que o módulo procura no Windows: ele deixa de encontrar aqueles elementos, e nada mais nele muda. O resultado
/// também tem hash fixo.
/// </summary>
public sealed record GlassModuleEdit(IReadOnlyList<string> Unseen, string Sha256X64, string Sha256Arm64)
{
    public string Sha256(bool arm64) => arm64 ? Sha256Arm64 : Sha256X64;

    /// <exception cref="InvalidOperationException">Um nome não aparece exatamente uma vez.</exception>
    public byte[] Apply(byte[] original)
    {
        byte[] changed = [.. original];
        foreach (var name in Unseen)
        {
            ReadOnlySpan<byte> text = System.Text.Encoding.Unicode.GetBytes(name);
            var at = original.AsSpan().IndexOf(text);
            if (at < 0 || original.AsSpan(at + 1).IndexOf(text) >= 0) throw new InvalidOperationException($"{name} não aparece uma única vez.");
            changed[at] = (byte)'-';
        }

        return changed;
    }
}

/// <summary>Tudo o que o Windows Glass pode baixar. Endereço, versão, tamanho e hash são fixos.</summary>
public static class GlassCatalog
{
    public const string WindhawkVersion = "1.7.3";
    public const string SetupSha256 = "5116CC1703384AAC88B8D7A3B57F172AEA5DA32B6DF7355FB2F8247D23813C8F";
    public const long SetupSize = 11_570_480;
    public const string SetupSigner = "Open Source Developer, Michael Maltsev";
    public static readonly Uri SetupAddress = new($"https://github.com/ramensoftware/windhawk/releases/download/v{WindhawkVersion}/windhawk_setup.exe");

    /// <summary>Windows 11 22H2. Antes dela, os componentes do Explorador e da barra são outros.</summary>
    public const int MinimumBuild = 22621;

    /// <summary>A instalação passa por cerca de 800 MB, que são removidos no fim; restam menos de 50 MB.</summary>
    public const long SpaceNeeded = 1_500_000_000;

    /// <summary>Bibliotecas que os módulos usam. Vêm do próprio Windhawk: nome de origem e nome que ele dá ao copiar.</summary>
    public static IReadOnlyList<(string Source, string Target)> Libraries { get; } = [("libc++.dll", "libc++.whl"), ("libunwind.dll", "libunwind.whl"), ("windhawk-mod-shim.dll", "windhawk-mod-shim.dll")];

    public static GlassModule Explorer { get; } = new("windows-11-file-explorer-styler", "1.7.2", ["explorer.exe"], [GlassPart.Explorer],
        "FD46BFB0BC486D82BE4F65A760D0C5A148382AD0953DB6B6488F6339DFFF4F46", "0B934B330B1CD41675E076A9F726B55324567BEE9774B0A82C4EDDC020B650DA");

    public static GlassModule Taskbar { get; } = new("windows-11-taskbar-styler", "1.11.2", ["explorer.exe"], [GlassPart.Taskbar],
        "F4463E1176D063B1C659A58CD63620B3955DEED269EB84DBA4C00FF5F0E93495", "89A013AC0928D7E35491820AADFBA7C2182C1E49B9F94C9483380698A5AE3250");

    /// <summary>Altura da barra e tamanho dos ícones. Só entra com a barra flutuante.</summary>
    public static GlassModule TaskbarSize { get; } = new("taskbar-icon-size", "1.3.11", ["explorer.exe"], [GlassPart.Taskbar],
        "08465FDBA44F98D4DDAAA6FC02CCBB61A4D6AC29540DF051CFBB86B4081DD51A", "C69372338AC4270E3823595988F28180C16A61E294D9D9F9A92235E0CCF44DC3");

    /// <summary>
    /// Aumenta os ícones da barra perto do ponteiro, em uma janela só de desenho por cima dos programas: nada é cortado no alto da barra, e os
    /// botões de verdade não mudam de lugar. Sem ele, a barra continua igual, só que parada. A previsão do tempo fica de fora: o módulo só
    /// oferece todos os botões do Windows ou nenhum, e o Iniciar continua com o zoom.
    /// </summary>
    public static GlassModule TaskbarZoom { get; } = new("taskbar-icon-pop-up-animation", "1.1.0", ["explorer.exe"], [GlassPart.Taskbar],
        "ED0AF8267D93EFA41494849FED7B61452F8E0523349A44C690426F4594ECD7F0", "451572789C29FBC18DCC1B32EDE8769873D235BC306F170343610887FFC0A3B5")
    {
        Edit = new(["WidgetsButton", "AugmentedEntryPointButton"], "59E94C9C68FFE0F2602963BBBAE9248A228630625B44C980A70F222012769C3D", "5F591E5835E2573EFFC837D83555CF646870BB55472C606ADFBCC61412252A8F"),
    };

    public static GlassModule StartMenu { get; } = new("windows-11-start-menu-styler", "1.8", ["StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe"], [GlassPart.StartMenu],
        "3C4BDE0F0F13C1AC4D151AAC0E793016E0B7FF4A1B68C8C5D73AA33D1CAAF47A", "D888110C9979852B1EAD0ADF1FF61E7D0BA6107F6A97C6B1A2FAA2871490016B");

    public static GlassModule Notifications { get; } = new("windows-11-notification-center-styler", "1.8", ["ShellExperienceHost.exe", "ShellHost.exe"], [GlassPart.Notifications, GlassPart.QuickSettings],
        "8928276296F1AB2CF55C8AFFFCCFC9C663519F21814EA80F32C4F0E6CDE4239B", "4B5CB6DEBDC129A4B81E77E6244BCF756AACD464D2E07CA3C6904C2CA6D920B3");

    public static GlassModule Menus { get; } = new("explorer-translucent-menus", "1.4.1", ["explorer.exe"], [GlassPart.ContextMenus],
        "BF2F43E7004EE96EF88E3E3454FFA1950A3C67493E895C731B43A670F331917D", "C2B5626FC6E5631B939680024EE45D349A3EB43C3B5DFE8B93F0D55B2D79224B");

    /// <summary>
    /// Entrega ao Explorador o desenho das pastas comuns, que o Windows não deixa trocar pelo registro. O autor o oferece para todos os processos;
    /// aqui ele só entra no Explorador, sem temas e, portanto, sem baixar nada.
    /// </summary>
    public static GlassModule FolderIcons { get; } = new("icon-resource-redirect", "1.3", ["explorer.exe"], [],
        "16C7AAA14837F0248CD86CB31B7313A7F7618737E7DB3F464FE77DC450BA58E9", "5549687FCBF6A15DA784C9A87139B665BF5D5C0494EF1B943FF0A82B6A449223");

    public static IReadOnlyList<GlassModule> Modules { get; } = [Explorer, Taskbar, TaskbarSize, TaskbarZoom, StartMenu, Notifications, Menus, FolderIcons];

    /// <summary>Módulos que versões anteriores colocaram. Nunca são baixados nem carregados: a lista só serve para retirá-los.</summary>
    public static IReadOnlyList<GlassModule> Retired { get; } =
    [
        TaskbarZoom with { Edit = null },
        new("taskbar-dock-animation", "1.9.3", ["explorer.exe"], [GlassPart.Taskbar],
            "F98085AECA850771F54CA3B6734CBBBA06AE224C8E2733C08DF65A241A110C7B", "2AC503E00331943F81FBD2C52CF973614D3EF08339AC40ECB28BE7611855A301"),
    ];

    /// <summary>Únicos processos em que o motor particular do T9Boost pode entrar.</summary>
    public static IReadOnlyList<string> Processes { get; } = [.. Modules.SelectMany(m => m.Processes).Distinct()];

    /// <summary>Módulos que só melhoram a barra: quando um deles falta ou não serve, os outros continuam.</summary>
    public static bool IsOptional(GlassModule module) => module == TaskbarSize || module == TaskbarZoom;

    public static GlassModule? Find(string id) => Modules.Concat(Retired).FirstOrDefault(m => m.Id == id);
    /// <summary>Módulo que dá a aparência da parte. É ele que diz se o efeito dela está em vigor.</summary>
    public static GlassModule For(GlassPart part) => Modules.First(m => m.Parts.Contains(part));

    /// <summary>Versões do Windhawk já instalado com que o T9Boost sabe conversar.</summary>
    public static bool Supports(Version version) => version >= new Version(1, 7, 3) && version < new Version(2, 0);
}
