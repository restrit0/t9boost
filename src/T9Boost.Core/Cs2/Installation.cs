using System.Globalization;
using T9Boost.Core.Files;
using T9Boost.Core.Games;

namespace T9Boost.Core.Cs2;

/// <summary>O Counter-Strike 2 deste computador, descoberto pelos arquivos da Steam. Somente leitura.</summary>
public sealed record Cs2Installation
{
    public required string Directory { get; init; }
    public required string Executable { get; init; }

    /// <summary>Versão que o próprio jogo mostra, como 1.42.0.2.</summary>
    public string? Version { get; init; }
    public string? Build { get; init; }

    /// <summary>Falso enquanto a Steam baixa ou atualiza o jogo.</summary>
    public bool? IsReady { get; init; }

    /// <summary>Nome de exibição da conta em uso. O nome de entrada, a senha e os códigos da Steam não são lidos.</summary>
    public string? Account { get; init; }
    public string? LaunchOptions { get; init; }
    public string? VideoFile { get; init; }

    /// <summary>Arquivos em que o jogo guarda preferências como o limite de FPS.</summary>
    public IReadOnlyList<string> ConvarFiles { get; init; } = [];
}

public static class Cs2Locator
{
    private const string App = "730";
    private const long FirstAccount = 76561197960265728;

    /// <param name="steam">Pasta da Steam; nula quando ela não foi encontrada.</param>
    /// <param name="activeUser">Conta aberta agora na Steam, informada por ela no registro; zero ou nulo quando não há.</param>
    /// <param name="chosen">Executável apontado pelo usuário, quando a busca automática não basta.</param>
    public static Cs2Installation? Find(string? steam, long? activeUser, string? chosen = null)
    {
        var directory = chosen is not null ? DirectoryOf(chosen) : null;
        KeyValues? manifest = null;
        if (steam is not null)
            foreach (var library in GameLibrary.SteamLibraries(steam))
            {
                var apps = Path.Combine(library, "steamapps");
                if (Read(Path.Combine(apps, $"appmanifest_{App}.acf")) is not { } text || KeyValues.Parse(text).Child("AppState") is not { } state || state["installdir"] is not { Length: > 0 } folder) continue;
                var found = Path.GetFullPath(Path.Combine(apps, "common", folder));
                if (!PathGuard.IsStrictlyInside(found, Path.GetFullPath(apps)) || !File.Exists(ExecutableOf(found))) continue;
                if (directory is not null && !PathGuard.Comparer.Equals(directory, found)) continue;
                (directory, manifest) = (found, state);
                break;
            }

        if (directory is null) return null;
        var user = steam is null ? null : UserFolder(steam, activeUser);
        var configuration = user is null ? null : Path.Combine(user, App, "local", "cfg");
        return new()
        {
            Directory = directory, Executable = ExecutableOf(directory), Version = VersionOf(directory), Build = manifest?["buildid"],
            // 4 significa "instalado por completo"; outros bits indicam atualização, validação ou download.
            IsReady = int.TryParse(manifest?["StateFlags"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags) ? flags == 4 : null,
            Account = user is null ? null : AccountName(steam!, Path.GetFileName(user)), LaunchOptions = user is null ? null : LaunchOptionsOf(user),
            VideoFile = Existing(configuration, "cs2_video.txt"),
            ConvarFiles = configuration is null || !System.IO.Directory.Exists(configuration) ? [] : [.. new[] { "cs2_machine_convars.vcfg", "cs2_user_convars_0_slot0.vcfg" }.Select(f => Existing(configuration, f)).OfType<string>()],
        };
    }

    /// <summary>Pasta do jogo a partir do cs2.exe, conferida pela estrutura e pelo arquivo de versão.</summary>
    public static string? DirectoryOf(string executable)
    {
        if (!Path.GetFileName(executable).Equals("cs2.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(executable)) return null;
        // ...\game\bin\win64\cs2.exe
        var directory = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executable)!, "..", "..", ".."));
        return PathGuard.Comparer.Equals(ExecutableOf(directory), Path.GetFullPath(executable)) && VersionOf(directory) is not null ? directory : null;
    }

    /// <summary>Comandos do console que reproduzem as gravações baixadas, da mais nova à mais antiga. Uma demo é o cenário que menos varia.</summary>
    public static IReadOnlyList<string> Replays(string directory, int limit = 5)
    {
        var root = Path.Combine(directory, "game", "csgo");
        try
        {
            return [.. new[] { "", "replays" }.Where(f => System.IO.Directory.Exists(Path.Combine(root, f))).SelectMany(f => new DirectoryInfo(Path.Combine(root, f)).EnumerateFiles("*.dem").Select(d => (Command: $"playdemo {(f.Length > 0 ? f + "/" : "")}{Path.GetFileNameWithoutExtension(d.Name)}", d.LastWriteTimeUtc)))
                .Where(d => !d.Command.AsSpan(9).ContainsAny(" ;\"")).OrderByDescending(d => d.LastWriteTimeUtc).Take(limit).Select(d => d.Command)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string ExecutableOf(string directory) => Path.Combine(directory, "game", "bin", "win64", "cs2.exe");

    private static string? VersionOf(string directory)
    {
        var lines = Read(Path.Combine(directory, "game", "csgo", "steam.inf"))?.Split('\n').Select(l => l.Trim()).ToList();
        return lines?.Contains("appID=" + App) == true ? lines.FirstOrDefault(l => l.StartsWith("PatchVersion=", StringComparison.Ordinal))?["PatchVersion=".Length..] : null;
    }

    private static string? UserFolder(string steam, long? activeUser)
    {
        var root = Path.Combine(steam, "userdata");
        if (activeUser is > 0 && System.IO.Directory.Exists(Path.Combine(root, activeUser.Value.ToString(CultureInfo.InvariantCulture)))) return Path.Combine(root, activeUser.Value.ToString(CultureInfo.InvariantCulture));
        if (Read(Path.Combine(steam, "config", "loginusers.vdf")) is { } text && KeyValues.Parse(text).Child("users") is { } users
            && users.Children.FirstOrDefault(u => u.Value["MostRecent"] == "1").Key is { } recent && long.TryParse(recent, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > FirstAccount
            && Path.Combine(root, (id - FirstAccount).ToString(CultureInfo.InvariantCulture)) is var folder && System.IO.Directory.Exists(folder)) return folder;
        // Sem saber quem está usando a Steam, só uma conta sem concorrentes pode ser escolhida.
        try
        {
            var candidates = System.IO.Directory.Exists(root) ? System.IO.Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, App, "local", "cfg", "cs2_video.txt"))).ToList() : [];
            return candidates.Count == 1 ? candidates[0] : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? AccountName(string steam, string account) =>
        long.TryParse(account, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Read(Path.Combine(steam, "config", "loginusers.vdf")) is { } text
            ? KeyValues.Parse(text).Child("users")?.Child((id + FirstAccount).ToString(CultureInfo.InvariantCulture))?["PersonaName"] : null;

    private static string? LaunchOptionsOf(string user) => Read(Path.Combine(user, "config", "localconfig.vdf"), 32) is { } text
        ? KeyValues.Parse(text).Child("UserLocalConfigStore")?.Child("Software")?.Child("Valve")?.Child("Steam")?.Child("apps")?.Child(App) is { } app ? app["LaunchOptions"] ?? "" : "" : null;

    private static string? Existing(string? directory, string name) => directory is not null && File.Exists(Path.Combine(directory, name)) ? Path.Combine(directory, name) : null;

    private static string? Read(string file, int megabytes = 4)
    {
        try
        {
            return File.Exists(file) && new FileInfo(file).Length < megabytes * 1024L * 1024 ? File.ReadAllText(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Aponta parâmetros antigos nas opções de inicialização. O T9Boost não acrescenta nem remove nenhum.</summary>
public static class LaunchOptions
{
    private static readonly Dictionary<string, string> Unproven = new(StringComparer.OrdinalIgnoreCase)
    {
        ["-high"] = "aumenta a prioridade do jogo inteiro e pode atrasar áudio, mouse e rede", ["-threads"] = "herdado do CS:GO, sem comprovação no CS2", ["-heapsize"] = "herdado de versões antigas do motor, sem comprovação no CS2",
        ["-tickrate"] = "herdado do CS:GO: no CS2 o servidor define o ritmo", ["+mat_queue_mode"] = "não existe mais no CS2", ["+cl_forcepreload"] = "não existe mais no CS2",
    };

    public static IReadOnlyList<(string Name, string Reason)> Questionable(string? options) =>
        [.. Words(options).Where(Unproven.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).Select(w => (w, Unproven[w]))];

    public static bool Has(string? options, string name) => Words(options).Contains(name, StringComparer.OrdinalIgnoreCase);

    private static string[] Words(string? options) => options?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}
