using System.Text;
using System.Text.Json;
using T9Boost.Core.Files;

namespace T9Boost.Core.Games;

public sealed record InstalledGame(string Name, string Launcher, string Id, string Directory, long? Size)
{
    public bool IsCounterStrike2 => Launcher == "Steam" && Id == "730";
}

/// <summary>Jogos reconhecidos pelo nome do executável, para os que não vêm da Steam nem da Epic Games.</summary>
public static class KnownGames
{
    private static readonly Dictionary<string, string> Executables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs2.exe"] = "Counter-Strike 2", ["VALORANT-Win64-Shipping.exe"] = "VALORANT", ["FortniteClient-Win64-Shipping.exe"] = "Fortnite",
        ["GTA5.exe"] = "Grand Theft Auto V", ["GTA5_Enhanced.exe"] = "Grand Theft Auto V", ["League of Legends.exe"] = "League of Legends",
        ["dota2.exe"] = "Dota 2", ["RobloxPlayerBeta.exe"] = "Roblox", ["RocketLeague.exe"] = "Rocket League",
        ["r5apex.exe"] = "Apex Legends", ["r5apex_dx12.exe"] = "Apex Legends", ["Overwatch.exe"] = "Overwatch", ["RDR2.exe"] = "Red Dead Redemption 2",
        ["EscapeFromTarkov.exe"] = "Escape from Tarkov", ["Minecraft.Windows.exe"] = "Minecraft", ["TslGame.exe"] = "PUBG: BATTLEGROUNDS",
    };

    public static string? Find(string executable) => Executables.GetValueOrDefault(executable);
}

/// <summary>Jogo em execução, o processo que mais provavelmente desenha a imagem e o executável dele.</summary>
public sealed record GameActivity(string Name, int? ProcessId, bool ExclusiveFullScreen, string? Path = null);

/// <summary>Descobre jogos lendo os arquivos de instalação dos launchers. Somente leitura: nada nos jogos é alterado.</summary>
public static class GameLibrary
{
    // Componentes que a Steam lista como aplicativos, mas não são jogos. O Wallpaper Engine fica sempre aberto.
    private static readonly HashSet<string> NotGames = ["228980", "1070560", "1391110", "1628350", "1493710", "250820", "431960"];

    public static IReadOnlyList<InstalledGame> Steam(string steamDirectory)
    {
        var games = new Dictionary<string, InstalledGame>();
        foreach (var library in SteamLibraries(steamDirectory))
        {
            var apps = Path.Combine(library, "steamapps");
            foreach (var manifest in Files(apps, "appmanifest_*.acf"))
            {
                if (TryRead(manifest) is not { } text || KeyValues.Parse(text).Child("AppState") is not { } state) continue;
                if (state["appid"] is not { Length: > 0 } id || state["installdir"] is not { Length: > 0 } folder || NotGames.Contains(id)) continue;
                var directory = Path.Combine(apps, "common", folder);
                if (!PathGuard.IsStrictlyInside(Path.GetFullPath(directory), Path.GetFullPath(apps)) || !Directory.Exists(directory)) continue;
                games[id] = new(state["name"] ?? folder, "Steam", id, directory, long.TryParse(state["SizeOnDisk"], out var size) ? size : null);
            }
        }

        return [.. games.Values.OrderByDescending(g => g.IsCounterStrike2).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Última vez que a Steam registrou o jogo aberto. Nulo para as outras lojas e para um jogo que nunca foi aberto.</summary>
    public static DateTime? LastPlayed(InstalledGame game)
    {
        if (game.Launcher != "Steam" || !game.Id.All(char.IsAsciiDigit)) return null;
        // ...\steamapps\common\<pasta do jogo>
        if (Path.GetDirectoryName(Path.GetDirectoryName(game.Directory)) is not { Length: > 0 } apps || TryRead(Path.Combine(apps, $"appmanifest_{game.Id}.acf")) is not { } text) return null;
        return long.TryParse(KeyValues.Parse(text).Child("AppState")?["LastPlayed"], out var seconds) && seconds is > 1_000_000_000 and < 10_000_000_000 ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : null;
    }

    public static IReadOnlyList<string> SteamLibraries(string steamDirectory)
    {
        var libraries = new List<string> { steamDirectory };
        if (TryRead(Path.Combine(steamDirectory, "steamapps", "libraryfolders.vdf")) is { } text && KeyValues.Parse(text).Child("libraryfolders") is { } folders)
            libraries.AddRange(folders.Children.Select(c => c.Value["path"]).OfType<string>());
        return [.. libraries.Select(l => l.Replace('/', Path.DirectorySeparatorChar)).Distinct(PathGuard.Comparer).Where(Directory.Exists)];
    }

    public static IReadOnlyList<InstalledGame> Epic(string programData)
    {
        var games = new List<InstalledGame>();
        foreach (var file in Files(Path.Combine(programData, "Epic", "EpicGamesLauncher", "Data", "Manifests"), "*.item"))
        {
            try
            {
                using var json = JsonDocument.Parse(TryRead(file) ?? "{}");
                var root = json.RootElement;
                if (!root.TryGetProperty("DisplayName", out var name) || !root.TryGetProperty("InstallLocation", out var location) || !root.TryGetProperty("AppName", out var id)) continue;
                if (root.TryGetProperty("bIsApplication", out var app) && app.ValueKind == JsonValueKind.False) continue;
                if (location.GetString() is not { Length: > 0 } directory || !Directory.Exists(directory)) continue;
                games.Add(new(name.GetString() ?? "", "Epic Games", id.GetString() ?? "", directory, root.TryGetProperty("InstallSize", out var size) && size.TryGetInt64(out var s) ? s : null));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                // Manifesto corrompido ou em formato novo: o jogo apenas não aparece.
            }
        }

        return games;
    }

    private static IEnumerable<string> Files(string directory, string pattern)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetFiles(directory, pattern) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? TryRead(string file)
    {
        try
        {
            return File.Exists(file) && new FileInfo(file).Length < 4 * 1024 * 1024 ? File.ReadAllText(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Leitor do formato KeyValues (VDF) da Valve.</summary>
public sealed class KeyValues
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, KeyValues> _children = new(StringComparer.OrdinalIgnoreCase);

    public string? this[string key] => _values.GetValueOrDefault(key);
    public IReadOnlyDictionary<string, KeyValues> Children => _children;
    public KeyValues? Child(string name) => _children.GetValueOrDefault(name);

    public static KeyValues Parse(string text)
    {
        var root = new KeyValues();
        var stack = new Stack<KeyValues>([root]);
        string? key = null;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '"':
                    var token = new StringBuilder();
                    for (i++; i < text.Length && text[i] != '"'; i++)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length) i++;
                        token.Append(text[i]);
                    }

                    if (key is null) key = token.ToString();
                    else
                    {
                        stack.Peek()._values[key] = token.ToString();
                        key = null;
                    }

                    break;
                case '{' when key is not null && stack.Count < 64:
                    var child = new KeyValues();
                    stack.Peek()._children[key] = child;
                    stack.Push(child);
                    key = null;
                    break;
                case '}':
                    if (stack.Count > 1) stack.Pop();
                    key = null;
                    break;
                case '/' when i + 1 < text.Length && text[i + 1] == '/':
                    while (i < text.Length && text[i] != '\n') i++;
                    break;
            }
        }

        return root;
    }
}
