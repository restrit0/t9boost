namespace T9Boost.Core.Games;

/// <summary>O que se sabe do programa em primeiro plano sem abrir a memória dele.</summary>
/// <param name="GpuPercent">Uso do motor 3D da placa de vídeo só por este programa.</param>
public sealed record ForegroundProgram(string Path, bool CoversMonitor, double? GpuPercent);

/// <summary>Reconhece um jogo que nenhum launcher informou: ocupa o monitor inteiro e desenha em 3D de forma contínua.</summary>
public static class GameHeuristics
{
    private const double MinimumGpu = 15;

    /// <summary>Programas que ocupam a tela e usam a placa de vídeo, mas não são jogos.</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "msedgewebview2", "firefox", "opera", "brave", "vivaldi", "arc", "zen",
        "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "mpv", "PotPlayerMini64", "wmplayer", "Microsoft.Media.Player", "kodi", "plex", "Stremio", "stremio-shell-ng", "Spotify", "Netflix",
        "POWERPNT", "WINWORD", "EXCEL", "ONENOTE", "AcroRd32", "Acrobat", "Photoshop", "Illustrator", "AfterFX", "Adobe Premiere Pro", "InDesign", "Lightroom", "Adobe Media Encoder",
        "blender", "Figma", "Resolve", "CapCut", "obs64", "Code", "Cursor", "devenv", "Discord", "WhatsApp", "Telegram", "ms-teams", "Zoom", "claude", "ChatGPT",
        "steam", "steamwebhelper", "EpicGamesLauncher", "Battle.net", "RiotClientServices", "RiotClientUx", "EADesktop", "UbisoftConnect", "upc", "GalaxyClient", "XboxPcApp",
        "wallpaper32", "wallpaper64", "Lively", "mstsc", "parsecd", "AnyDesk", "TeamViewer", "sunshine", "moonlight", "T9Boost",
    };

    public static bool IsLikelyGame(ForegroundProgram program, string windowsDirectory) =>
        program is { CoversMonitor: true, GpuPercent: >= MinimumGpu } && CanBeGame(program.Path, windowsDirectory);

    public static bool CanBeGame(string path, string windowsDirectory) =>
        !Files.PathGuard.IsInside(path, windowsDirectory) && !NotGames.Contains(System.IO.Path.GetFileNameWithoutExtension(path));
}
