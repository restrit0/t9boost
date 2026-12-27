using T9Boost.Core.Games;

namespace T9Boost.Core.StartMenu;

/// <summary>Um cartão do estilo Jogos: um jogo da Steam ou da Epic, ou um aplicativo da lista do Windows que é jogo ou loja de jogos.</summary>
public sealed record StartGame(string Name, InstalledGame? Installed, StartApp? App);

public static class StartGames
{
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "steam", "valorant", "roblox player", "roblox", "fivem", "redm", "riot client", "league of legends", "epic games launcher", "minecraft launcher", "minecraft", "battle.net", "ea", "ea app",
        "ubisoft connect", "gog galaxy", "rockstar games launcher", "xbox", "faceit", "faceit ac", "geforce now", "overwatch", "osu!", "san andreas multiplayer", "sa-mp", "gta san andreas", "grand theft auto san andreas", "open.mp launcher", "genshin impact", "wuthering waves", "honkai: star rail", "gamers club", "medal",
    };

    // Só para proteger o jogo, não para jogar.
    private static readonly HashSet<string> Helpers = new(StringComparer.Ordinal) { "faceit ac", "medal" };

    // Abrem jogos, mas não são um: ficam fora da coluna de jogos do Painel.
    private static readonly HashSet<string> Stores = new(StringComparer.Ordinal)
    {
        "steam", "riot client", "epic games launcher", "battle.net", "ea", "ea app", "ubisoft connect", "gog galaxy", "rockstar games launcher", "xbox", "faceit", "geforce now", "gamers club",
    };

    /// <summary>Como um item é guardado nas listas do Painel: o identificador do aplicativo ou, para um jogo sem atalho, a loja e o número dele.</summary>
    public static string KeyOf(StartGame game) => game.Installed is { } g ? $"{g.Launcher}:{g.Id}" : game.App!.Id;

    /// <summary>A coluna antes de o usuário escolher: o Counter-Strike 2 e os jogos que ele já tinha fixado. Nunca tudo o que está instalado.</summary>
    /// <param name="pins">Fixados, na ordem.</param>
    public static IReadOnlyList<string> First(IReadOnlyList<InstalledGame> installed, IReadOnlyList<StartApp> pins)
    {
        var names = installed.Select(g => StartCatalog.Normalize(g.Name)).ToHashSet();
        var pinned = pins.Where(p => !IsStore(new(p.Name, null, p)) && (IsGame(p) || names.Contains(StartCatalog.Normalize(p.Name)))).Select(p => KeyOf(p, installed));
        return [.. installed.Where(g => g.IsCounterStrike2).Select(g => KeyOf(new(g.Name, g, null))).Concat(pinned).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>O jogo de uma chave guardada, ou nulo quando ele não está mais no computador.</summary>
    public static StartGame? Find(string key, IReadOnlyList<InstalledGame> installed, IReadOnlyList<StartApp> apps)
    {
        if (installed.FirstOrDefault(g => key.Equals($"{g.Launcher}:{g.Id}", StringComparison.OrdinalIgnoreCase)) is { } game) return new(game.Name, game, null);
        return apps.FirstOrDefault(a => key.Equals(a.Id, StringComparison.OrdinalIgnoreCase)) is { } app ? new(app.Name, null, app) : null;
    }

    /// <summary>A chave de um aplicativo levado para os jogos: a da loja, quando ele é o atalho de um jogo instalado por ela.</summary>
    public static string KeyOf(StartApp app, IReadOnlyList<InstalledGame> installed) =>
        installed.FirstOrDefault(g => StartCatalog.Normalize(g.Name) == StartCatalog.Normalize(app.Name)) is { } game ? KeyOf(new(game.Name, game, null)) : app.Id;

    public static bool IsStore(StartGame game) => game.Installed is null && Stores.Contains(StartCatalog.Normalize(game.Name));

    public static bool IsGame(StartApp app)
    {
        var name = StartCatalog.Normalize(app.Name);
        return (Known.Contains(name) && !Helpers.Contains(name)) || (app.Target is { } target && KnownGames.Find(target[(target.LastIndexOf('\\') + 1)..]) is not null);
    }

    /// <summary>Jogos instalados e os aplicativos de jogos, sem repetir o mesmo nome. Os abertos há menos tempo vêm primeiro.</summary>
    /// <param name="lastPlayed">Última abertura conhecida de um cartão; nulo quando não há registro.</param>
    public static IReadOnlyList<StartGame> Build(IReadOnlyList<InstalledGame> installed, IReadOnlyList<StartApp> apps, Func<StartGame, DateTime?> lastPlayed)
    {
        var names = installed.Select(g => StartCatalog.Normalize(g.Name)).ToHashSet();
        var games = installed.Select(g => new StartGame(g.Name, g, null)).Concat(apps.Where(a => IsGame(a) && !names.Contains(StartCatalog.Normalize(a.Name))).Select(a => new StartGame(a.Name, null, a)));
        return [.. games.Select((g, i) => (Game: g, Order: i, At: lastPlayed(g))).OrderByDescending(g => g.At ?? DateTime.MinValue).ThenBy(g => g.Order).Select(g => g.Game)];
    }

    /// <summary>Endereço que abre o jogo pela própria loja. Só identificadores com o formato delas são aceitos.</summary>
    public static string? AddressOf(InstalledGame game) => game.Launcher switch
    {
        "Steam" when game.Id.Length is > 0 and < 12 && game.Id.All(char.IsAsciiDigit) => $"steam://rungameid/{game.Id}",
        "Epic Games" when game.Id.Length is > 0 and < 128 && game.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') => $"com.epicgames.launcher://apps/{game.Id}?action=launch&silent=true",
        _ => null,
    };

    /// <summary>Cor marcante de um ícone, para o fundo do cartão. Um ícone sem cor recebe um azul-acinzentado.</summary>
    /// <param name="pixels">Azul, verde, vermelho e opacidade de cada ponto.</param>
    public static (byte Red, byte Green, byte Blue) ColorOf(ReadOnlySpan<byte> pixels)
    {
        // Um voto por faixa de matiz: a média de cores diferentes daria um tom que o ícone não tem.
        Span<double> weight = stackalloc double[12], red = stackalloc double[12], green = stackalloc double[12], blue = stackalloc double[12];
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2], high = Math.Max(r, Math.Max(g, b)), spread = high - Math.Min(r, Math.Min(g, b));
            if (pixels[i + 3] < 128 || spread < 40 || high < 50) continue;
            var hue = high == r ? (g - b) / spread : high == g ? 2 + ((b - r) / spread) : 4 + ((r - g) / spread);
            var slot = (int)Math.Floor((((hue + 6) % 6) * 2) + 0.5) % 12;
            var vote = spread / 255;
            (weight[slot], red[slot], green[slot], blue[slot]) = (weight[slot] + vote, red[slot] + (r * vote), green[slot] + (g * vote), blue[slot] + (b * vote));
        }

        var best = 0;
        for (var i = 1; i < 12; i++) if (weight[i] > weight[best]) best = i;
        if (weight[best] < pixels.Length / 4 * 0.01) return (62, 78, 104);
        var top = Math.Max(red[best], Math.Max(green[best], blue[best])) / weight[best];
        var scale = Math.Clamp(top, 120, 205) / top / weight[best]; // O nome e o botão são brancos: nem claro demais, nem apagado.
        return (Limit(red[best] * scale), Limit(green[best] * scale), Limit(blue[best] * scale));

        static byte Limit(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
    }
}
