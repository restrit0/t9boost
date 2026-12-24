using System.Text;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Programs;

/// <summary>Programa registrado no Windows, como em Configurações > Aplicativos instalados.</summary>
public sealed record InstalledProgram
{
    /// <summary>Chave do registro, usada para reler o desinstalador na hora de executar.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public long? Size { get; init; }
    public DateTime? InstalledUtc { get; init; }
    public string? Location { get; init; }
    public string? Icon { get; init; }
    public string Uninstaller { get; init; } = "";

    /// <summary>Executável principal, quando o registro o informa.</summary>
    public string? Executable => Icon is not null && Icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Icon : null;
}

public enum ProgramUse
{
    /// <summary>Aberto agora ou inicia com o Windows.</summary>
    Active,
    Frequent,
    Occasional,
    Rare,
    Abandoned,

    /// <summary>Componente de que outros programas ou o hardware dependem.</summary>
    Essential,

    /// <summary>Não há registro de abertura. Isso não prova que o programa não é usado.</summary>
    Unknown,
}

/// <summary>Uma abertura registrada pelo Windows: um caminho de executável ou o identificador do aplicativo na barra de tarefas.</summary>
public sealed record LaunchRecord(string Target, DateTime LastUtc);

public sealed record ProgramAssessment(InstalledProgram Program, ProgramUse Use, DateTime? LastUsedUtc, string? Purpose)
{
    public bool IsRarelyUsed => Use is ProgramUse.Rare or ProgramUse.Abandoned;

    public string Label => Use switch
    {
        ProgramUse.Active => "Em uso", ProgramUse.Frequent => "Usado com frequência", ProgramUse.Occasional => "Uso ocasional", ProgramUse.Rare => "Pouco utilizado",
        ProgramUse.Abandoned => "Possivelmente abandonado", ProgramUse.Essential => "Essencial", _ => "Sem registro de uso",
    };
}

/// <summary>Classifica programas somente com evidência. Tempo de instalação nunca é tratado como falta de uso.</summary>
public static class ProgramCatalog
{
    private static readonly string[] EssentialWords =
    [
        "redistributable", "runtime", "webview2", ".net ", "visual c++", "driver", "chipset", "geforce", "nvidia", "radeon", "amd software", "realtek", "intel(r)", "intel®",
        "directx", "vulkan", "openal", "physx", "anti-cheat", "anticheat", "easyanticheat", "battleye", "vanguard", "faceit ac", "antivirus", "antivírus", "defender",
        "windows sdk", "update health", "pc health", "java(tm)", "bonjour", "certificado", "token", "warsaw", "t9boost",
    ];

    // Só o que é de conhecimento geral. Um programa fora da lista aparece sem finalidade, nunca com um palpite.
    private static readonly (string Word, string Purpose)[] Purposes =
    [
        ("chrome", "Navegador de internet"), ("firefox", "Navegador de internet"), ("microsoft edge", "Navegador de internet"), ("brave", "Navegador de internet"), ("opera", "Navegador de internet"),
        ("discord", "Conversa por voz e texto"), ("spotify", "Música"), ("whatsapp", "Mensagens"), ("telegram", "Mensagens"), ("zoom", "Videochamadas"), ("teams", "Reuniões e mensagens"),
        ("steam", "Loja e biblioteca de jogos"), ("epic games", "Loja e biblioteca de jogos"), ("battle.net", "Loja e biblioteca de jogos"), ("ea app", "Loja e biblioteca de jogos"), ("ubisoft connect", "Loja e biblioteca de jogos"), ("gog galaxy", "Loja e biblioteca de jogos"),
        ("photoshop", "Edição de imagens"), ("illustrator", "Desenho vetorial"), ("premiere", "Edição de vídeo"), ("after effects", "Animação e efeitos de vídeo"), ("creative cloud", "Gerencia os aplicativos da Adobe"),
        ("davinci", "Edição de vídeo"), ("blender", "Modelagem 3D"), ("obs studio", "Gravação e transmissão de tela"), ("vlc", "Reprodutor de vídeo"), ("handbrake", "Conversão de vídeo"),
        ("visual studio code", "Editor de código"), ("github desktop", "Controle de versões de código"), ("node.js", "Execução de código JavaScript"), ("git", "Controle de versões de código"), ("docker", "Contêineres para desenvolvimento"), ("python", "Linguagem de programação"),
        ("7-zip", "Arquivos compactados"), ("winrar", "Arquivos compactados"), ("acrobat", "Leitura de PDF"), ("office", "Documentos, planilhas e apresentações"), ("libreoffice", "Documentos, planilhas e apresentações"),
        ("anydesk", "Acesso remoto"), ("teamviewer", "Acesso remoto"), ("claude", "Assistente de IA"), ("chatgpt", "Assistente de IA"), ("onedrive", "Armazenamento em nuvem"), ("dropbox", "Armazenamento em nuvem"), ("google drive", "Armazenamento em nuvem"),
    ];

    // Palavras comuns demais para ligar um registro de abertura a um programa.
    private static readonly HashSet<string> Generic = new(["microsoft", "adobe", "google", "windows", "software", "version", "desktop", "update", "tools", "games", "studio", "corporation", "player", "client", "launcher", "team"], StringComparer.OrdinalIgnoreCase);

    public static bool IsEssential(string name)
    {
        name = name.ToLowerInvariant();
        return Array.Exists(EssentialWords, w => name.Contains(w, StringComparison.Ordinal));
    }

    public static string? PurposeOf(string name)
    {
        var words = " " + new string([.. name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : ' ')]) + " ";
        foreach (var (word, purpose) in Purposes)
            if (words.Contains($" {word} ", StringComparison.Ordinal)) return purpose;
        return null;
    }

    public static ProgramAssessment Assess(InstalledProgram p, IReadOnlyList<LaunchRecord> launches, IReadOnlyCollection<string> active, DateTime nowUtc)
    {
        var purpose = PurposeOf(p.Name);
        DateTime? last = null;
        foreach (var launch in launches)
            if ((last is null || launch.LastUtc > last) && launch.LastUtc <= nowUtc.AddDays(1) && Belongs(p, launch.Target)) last = launch.LastUtc;

        var use = IsEssential(p.Name) ? ProgramUse.Essential
            : active.Any(a => IsOwnPath(p, a)) ? ProgramUse.Active
            : last is null ? ProgramUse.Unknown
            : (nowUtc - last.Value).TotalDays switch { < 30 => ProgramUse.Frequent, < 90 => ProgramUse.Occasional, < 180 => ProgramUse.Rare, _ => ProgramUse.Abandoned };
        // Recém-instalado ou atualizado há pouco: ainda não houve tempo para concluir que não é usado.
        if (use is ProgramUse.Rare or ProgramUse.Abandoned && p.InstalledUtc is { } installed && nowUtc - installed < TimeSpan.FromDays(90)) use = ProgramUse.Occasional;
        return new(p, use, last, purpose);
    }

    private static bool IsOwnPath(InstalledProgram p, string path) =>
        p.Location is { Length: > 3 } location && PathGuard.IsInside(path, location) || p.Executable is { } exe && PathGuard.Comparer.Equals(path, exe);

    /// <summary>A ligação por nome só pode tornar o uso mais recente, nunca mais antigo: na dúvida, o programa é considerado usado.</summary>
    private static bool Belongs(InstalledProgram p, string target)
    {
        if (IsOwnPath(p, target)) return true;
        var name = target.ToLowerInvariant();
        return ProtectionPolicy.Words(p.Name).Any(w => w.Length >= 4 && !Generic.Contains(w) && name.Contains(w, StringComparison.Ordinal));
    }
}

/// <summary>Interpreta uma linha de comando do registro sem passar por um interpretador de comandos.</summary>
public static class CommandLine
{
    public static bool TrySplit(string command, Func<string, bool> exists, out string file, out string arguments)
    {
        (file, arguments) = ("", "");
        command = Environment.ExpandEnvironmentVariables(command).Trim();
        if (command.Length == 0) return false;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end < 2) return false;
            (file, arguments) = (command[1..end], command[(end + 1)..].Trim());
            return exists(file);
        }

        // Sem aspas, o caminho pode ter espaços: vale o menor trecho que existe no disco.
        for (var i = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0; i = command.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase))
        {
            var end = i + 4;
            if (end < command.Length && !char.IsWhiteSpace(command[end])) continue;
            if (!exists(command[..end])) continue;
            (file, arguments) = (command[..end], command[end..].Trim());
            return true;
        }

        return false;
    }

    /// <summary>Para o Windows Installer, "/I" abre manutenção; "/X" desinstala. Só o código do produto é aproveitado.</summary>
    public static string? MsiProduct(string command)
    {
        if (!command.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return null;
        var start = command.IndexOf('{');
        var end = command.IndexOf('}', start + 1);
        return start >= 0 && end > start && Guid.TryParse(command[start..(end + 1)], out var id) ? id.ToString("B").ToUpperInvariant() : null;
    }
}
