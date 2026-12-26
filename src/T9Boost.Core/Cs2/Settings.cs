namespace T9Boost.Core.Cs2;

public enum BackgroundAction
{
    /// <summary>Cede o processador ao jogo e volta ao normal depois. Nada é fechado.</summary>
    LowerPriority,

    /// <summary>Pede para fechar, como no X da janela, e reabre depois do jogo.</summary>
    Close,
}

/// <summary>Programa que o usuário autorizou o T9Boost a controlar durante o CS2.</summary>
public sealed record BackgroundChoice(string Path, string Name, BackgroundAction Action);

/// <summary>Preferências do CS2 Boost. Nada acontece durante o jogo sem uma escolha explícita aqui.</summary>
public sealed record Cs2Settings
{
    /// <summary>cs2.exe apontado pelo usuário, quando a busca automática não encontra o jogo.</summary>
    public string? Executable { get; init; }
    public Cs2Profile Profile { get; init; } = Cs2Profile.SmartAuto;

    /// <summary>Aplica as escolhas abaixo quando o jogo abre e devolve tudo quando ele fecha.</summary>
    public bool Automatic { get; init; } = true;
    public bool GamingPower { get; init; }
    public bool ManageBackground { get; init; }
    public IReadOnlyList<BackgroundChoice> Programs { get; init; } = [];
    public Cs2Criteria Criteria { get; init; } = new();
    public Cs2TestOptions Test { get; init; } = new();

    /// <summary>Onde o jogo é medido. Precisa ser sempre o mesmo para os resultados poderem ser comparados.</summary>
    public string Scenario { get; init; } = "";

    /// <summary>Otimizações que ainda faltam testar na otimização inteligente.</summary>
    public IReadOnlyList<string> Queue { get; init; } = [];
}

/// <summary>Programas que podem atrapalhar o jogo, com o motivo. O que o Windows, a Steam e a proteção precisam nunca aparece.</summary>
public static class BackgroundCatalog
{
    private static readonly (string Name, string Reason)[] Known =
    [
        ("chrome", "Navegador: abas usam processador, memória e placa de vídeo."), ("msedge", "Navegador: abas usam processador, memória e placa de vídeo."), ("firefox", "Navegador: abas usam processador, memória e placa de vídeo."), ("opera", "Navegador: abas usam processador, memória e placa de vídeo."), ("brave", "Navegador: abas usam processador, memória e placa de vídeo."),
        ("wallpaper32", "Papel de parede animado: usa a placa de vídeo."), ("wallpaper64", "Papel de parede animado: usa a placa de vídeo."), ("lively", "Papel de parede animado: usa a placa de vídeo."),
        ("icue", "Controle de luzes: consulta os dispositivos o tempo todo."), ("rgbfusion", "Controle de luzes: consulta os dispositivos o tempo todo."), ("armourycrate", "Controle de luzes e atualizações."), ("signalrgb", "Controle de luzes: usa processador para os efeitos."), ("lghub", "Programa do mouse e teclado. Fechar pode desligar perfis e atalhos."),
        ("obs64", "Gravador ou transmissão: usa processador e placa de vídeo."), ("medal", "Gravador de clipes: grava o tempo todo."), ("overwolf", "Sobreposições de jogos."), ("epicgameslauncher", "Launcher de outra loja: pode baixar atualizações."), ("battle.net", "Launcher de outra loja: pode baixar atualizações."), ("eadesktop", "Launcher de outra loja: pode baixar atualizações."),
        ("dropbox", "Sincronização de arquivos: usa disco e internet."), ("googledrivefs", "Sincronização de arquivos: usa disco e internet."), ("onedrive", "Sincronização de arquivos: usa disco e internet."),
        ("discord", "Conversa por voz. Fechar encerra a chamada."), ("spotify", "Música. Fechar interrompe o som."), ("teams", "Reuniões e mensagens."), ("ms-teams", "Reuniões e mensagens."), ("creative cloud", "Serviços da Adobe: sincronizam e procuram atualizações."),
    ];

    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "steam", "steamwebhelper", "steamservice", "cs2", "faceitclient", "faceitservice", "faceit", "esportalclient", "gamersclub", "vgc", "vgtray", "easyanticheat", "beservice", "nvcontainer", "nvidia app", "nvdisplay.container", "amdrsserv", "radeonsoftware", "igfxem",
        "audiodg", "securityhealthsystray", "msmpeng", "voicemeeter", "voicemeeterpro", "voicemeeter8", "taskmgr", "windowsterminal", "presentmon", "t9boost", "t9boost.elevado", "t9boost.leitor", "windhawk", "sihost", "ctfmon", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
    };

    /// <summary>Nulo quando o T9Boost não deve oferecer nenhum controle sobre o programa.</summary>
    /// <param name="protectedDirectories">Pastas do Windows, da Steam e do próprio T9Boost.</param>
    public static string? ReasonFor(string path, bool hasWindow, IEnumerable<string> protectedDirectories)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (Never.Contains(name) || name.StartsWith("T9Boost", StringComparison.OrdinalIgnoreCase) || protectedDirectories.Any(d => Files.PathGuard.IsInside(path, d))) return null;
        if (Known.FirstOrDefault(k => name.StartsWith(k.Name, StringComparison.OrdinalIgnoreCase)).Reason is { } reason) return reason;
        // Sem janela pode ser serviço, driver ou proteção de terceiros: na dúvida, fica fora.
        return hasWindow ? "Programa aberto que divide o processador e a memória com o jogo." : null;
    }
}
