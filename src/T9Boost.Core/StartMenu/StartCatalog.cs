using System.Globalization;
using System.Text;
using System.Text.Json;
using T9Boost.Core.Programs;

namespace T9Boost.Core.StartMenu;

/// <param name="Id">Identificador do aplicativo no Windows, o mesmo que o menu original usa para abrir.</param>
/// <param name="Target">Executável, quando o Windows informa.</param>
public sealed record StartApp(string Id, string Name, string? Target = null);

public sealed record StartLetter(string Letter, IReadOnlyList<StartApp> Apps);

public enum LayoutPinKind
{
    Link,
    App,
}

/// <summary>Um item fixado no menu original: um atalho ou o identificador de um aplicativo.</summary>
public sealed record LayoutPin(LayoutPinKind Kind, string Value);

/// <summary>Uma página das Configurações do Windows, pelo endereço documentado pela Microsoft.</summary>
public sealed record SettingsPage(string Name, string Address, string Words);

/// <summary>Regras da lista de aplicativos: o que entra, a ordem, a pesquisa, os fixados e as sugestões.</summary>
public static class StartCatalog
{
    public const string Explorer = "Microsoft.Windows.Explorer", Settings = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    private const int WantedPins = 12;

    // O Windows lista junto os atalhos de ajuda e de páginas que os instaladores criam.
    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase) { ".url", ".htm", ".html", ".chm", ".hlp", ".txt", ".pdf", ".rtf", ".md", ".ini", ".xml" };
    private static readonly string[] Removers = ["desinstalar", "uninstall", "remover ", "remove "];

    private static readonly string[] Usual =
    [
        Explorer, Settings, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "Microsoft.WindowsStore_8wekyb3d8bbwe!App",
        "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", "Microsoft.Paint_8wekyb3d8bbwe!App", "MSEdge",
    ];

    public static IReadOnlyList<SettingsPage> Pages { get; } =
    [
        new("Tela", "ms-settings:display", "monitor resolucao brilho escala hz taxa de atualizacao"), new("Som", "ms-settings:sound", "audio volume microfone fone caixa"),
        new("Notificações", "ms-settings:notifications", "avisos nao incomodar"), new("Energia", "ms-settings:powersleep", "suspensao bateria tela desligar"),
        new("Armazenamento", "ms-settings:storagesense", "disco espaco"), new("Bluetooth e dispositivos", "ms-settings:bluetooth", "controle fone parear"),
        new("Mouse", "ms-settings:mousetouchpad", "ponteiro cursor velocidade"), new("Rede e internet", "ms-settings:network-status", "conexao cabo ip"),
        new("Wi-Fi", "ms-settings:network-wifi", "wifi rede sem fio internet"), new("VPN", "ms-settings:network-vpn", "rede"),
        new("Personalização", "ms-settings:personalization", "tema aparencia"), new("Tela de fundo", "ms-settings:personalization-background", "papel de parede wallpaper"),
        new("Cores", "ms-settings:colors", "tema escuro claro transparencia"), new("Barra de tarefas", "ms-settings:taskbar", "rodape icones"),
        new("Aplicativos instalados", "ms-settings:appsfeatures", "programas desinstalar remover"), new("Aplicativos padrão", "ms-settings:defaultapps", "navegador abrir com"),
        new("Aplicativos de inicialização", "ms-settings:startupapps", "iniciar com o windows ligar"), new("Sua conta", "ms-settings:yourinfo", "usuario foto perfil"),
        new("Data e hora", "ms-settings:dateandtime", "relogio fuso"), new("Idioma e região", "ms-settings:regionlanguage", "teclado portugues"),
        new("Modo de Jogo", "ms-settings:gaming-gamemode", "jogos fps"), new("Windows Update", "ms-settings:windowsupdate", "atualizacao atualizar"),
        new("Segurança do Windows", "ms-settings:windowsdefender", "antivirus defender virus"), new("Sobre o computador", "ms-settings:about", "sistema processador memoria nome versao"),
    ];

    /// <summary>Aplicativos de verdade, sem repetição e em ordem alfabética.</summary>
    public static IReadOnlyList<StartApp> Clean(IEnumerable<StartApp> found) =>
    [
        .. found.Where(IsApp).DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase).OrderBy(a => Normalize(a.Name), StringComparer.Ordinal),
    ];

    private static bool IsApp(StartApp app)
    {
        if (app.Id.Length == 0 || app.Name.Trim().Length == 0 || IsAddress(app.Id) || (app.Target is { } target && (IsAddress(target) || Documents.Contains(Extension(target)))) || Documents.Contains(Extension(app.Id))) return false;
        var name = Normalize(app.Name);
        return !Removers.Any(r => name.StartsWith(r, StringComparison.Ordinal));
    }

    private static bool IsAddress(string text) => text.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https:", StringComparison.OrdinalIgnoreCase);

    private static string Extension(string path)
    {
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = name.LastIndexOf('.');
        return dot < 0 ? "" : name[dot..];
    }

    public static IReadOnlyList<StartLetter> Group(IReadOnlyList<StartApp> apps) => [.. apps.GroupBy(a => Letter(a.Name)).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new StartLetter(g.Key, [.. g]))];

    private static string Letter(string name)
    {
        var first = Normalize(name.Trim())[..1];
        return char.IsAsciiLetterOrDigit(first[0]) ? first.ToUpperInvariant() : "#";
    }

    /// <summary>Do mais provável ao menos: o nome começa assim, uma palavra dele começa assim, as iniciais, qualquer parte e, por fim, o executável.</summary>
    public static IReadOnlyList<StartApp> Search(IReadOnlyList<StartApp> apps, string text, int limit = 60)
    {
        var wanted = Normalize(text.Trim());
        return wanted.Length == 0 ? [] : [.. apps.Select(a => (App: a, Rank: Rank(a, wanted))).Where(r => r.Rank >= 0).OrderBy(r => r.Rank).Take(limit).Select(r => r.App)];
    }

    private static int Rank(StartApp app, string wanted)
    {
        var name = Normalize(app.Name);
        if (name.StartsWith(wanted, StringComparison.Ordinal)) return 0;
        var words = name.Split([' ', '-', '.', '(', ':', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(wanted, StringComparison.Ordinal))) return 1;
        if (wanted.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(wanted, StringComparison.Ordinal)) return 2;
        if (name.Contains(wanted, StringComparison.Ordinal)) return 3;
        if (wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } parts && parts.All(p => name.Contains(p, StringComparison.Ordinal))) return 4;
        return app.Target is { } target && Normalize(target[(target.LastIndexOf('\\') + 1)..]).StartsWith(wanted, StringComparison.Ordinal) ? 5 : -1;
    }

    public static IReadOnlyList<SettingsPage> SearchPages(string text, int limit = 4)
    {
        var wanted = Normalize(text.Trim());
        if (wanted.Length < 2) return [];
        return [.. Pages.Select(p => (Page: p, Name: Normalize(p.Name)))
            .Select(p => (p.Page, Rank: p.Name.StartsWith(wanted, StringComparison.Ordinal) ? 0 : $" {p.Name} {p.Page.Words}".Contains(" " + wanted, StringComparison.Ordinal) ? 1 : -1))
            .Where(p => p.Rank >= 0).OrderBy(p => p.Rank).Take(limit).Select(p => p.Page)];
    }

    /// <summary>Os fixados que ainda existem, na ordem escolhida.</summary>
    public static IReadOnlyList<StartApp> Pinned(IReadOnlyList<StartApp> apps, IReadOnlyList<string> pins)
    {
        var known = apps.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
        return [.. pins.Select(known.GetValueOrDefault).OfType<StartApp>().Distinct()];
    }

    /// <summary>Aplicativos abertos há menos tempo que não estão fixados. Só o que o Windows registrou: sem registro, não há sugestão.</summary>
    public static IReadOnlyList<StartApp> Suggest(IReadOnlyList<StartApp> apps, IReadOnlyList<LaunchRecord> launches, IReadOnlyCollection<string> except, int limit)
    {
        var skipped = except.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Recent(apps, launches).Where(a => !skipped.Contains(a.Id)).Take(limit)];
    }

    private static IEnumerable<StartApp> Recent(IReadOnlyList<StartApp> apps, IReadOnlyList<LaunchRecord> launches)
    {
        var last = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var launch in launches)
            if (!last.TryGetValue(launch.Target, out var known) || known < launch.LastUtc) last[launch.Target] = launch.LastUtc;
        return apps.Select(a => (App: a, At: Latest(a))).Where(a => a.At is not null).OrderByDescending(a => a.At).Select(a => a.App);

        DateTime? Latest(StartApp app)
        {
            DateTime? at = last.TryGetValue(app.Id, out var byId) ? byId : null;
            return app.Target is { } target && last.TryGetValue(target, out var byTarget) && !(at > byTarget) ? byTarget : at;
        }
    }

    /// <summary>Lê o arquivo que o Windows cria com os fixados do menu original (Export-StartLayout). Itens desconhecidos são ignorados.</summary>
    public static IReadOnlyList<LayoutPin> ParseLayout(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("pinnedList", out var list) || list.ValueKind != JsonValueKind.Array) return [];
            var pins = new List<LayoutPin>();
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                foreach (var property in item.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() is not { Length: > 0 } value) continue;
                    if (property.Name == "desktopAppLink") pins.Add(new(LayoutPinKind.Link, value));
                    else if (property.Name is "packagedAppId" or "desktopAppId") pins.Add(new(LayoutPinKind.App, value));
                }
            }

            return pins;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Atalhos do menu original para os aplicativos da lista: pelo identificador, pelo executável ou pelo nome do atalho.</summary>
    /// <param name="resolve">Identificador e executável gravados em um atalho.</param>
    public static IReadOnlyList<string> Match(IReadOnlyList<StartApp> apps, IReadOnlyList<LayoutPin> pins, Func<string, (string? Id, string? Target)> resolve)
    {
        var found = new List<string>();
        foreach (var pin in pins)
        {
            var app = pin.Kind == LayoutPinKind.App ? ById(pin.Value) : FromLink(pin.Value);
            if (app is not null && !found.Contains(app.Id)) found.Add(app.Id);
        }

        return found;

        StartApp? ById(string? id) => id is null ? null : apps.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        StartApp? FromLink(string link)
        {
            var (id, target) = resolve(link);
            if (ById(id) is { } byId) return byId;
            var name = Normalize(link[(link.LastIndexOfAny(['\\', '/']) + 1)..]);
            if (name.EndsWith(".lnk", StringComparison.Ordinal)) name = name[..^4];
            var sameTarget = apps.Where(a => target is { Length: > 0 } && target.Equals(a.Target, StringComparison.OrdinalIgnoreCase)).ToList();
            // Vários aplicativos podem abrir pelo mesmo executável, com argumentos diferentes: nesse caso o nome decide.
            return sameTarget.FirstOrDefault(a => Normalize(a.Name) == name) ?? (sameTarget is [var only] ? only : apps.FirstOrDefault(a => Normalize(a.Name) == name));
        }
    }

    /// <summary>Primeira lista de fixados: os do menu original e, para não começar vazia, os mais recentes e os do próprio Windows.</summary>
    public static IReadOnlyList<string> FirstPins(IReadOnlyList<StartApp> apps, IReadOnlyList<string> imported, IReadOnlyList<LaunchRecord> launches)
    {
        var pins = imported.ToList();
        foreach (var id in Recent(apps, launches).Select(a => a.Id).Concat(Pinned(apps, Usual).Select(a => a.Id)))
        {
            if (pins.Count >= WantedPins) break;
            if (!pins.Contains(id, StringComparer.OrdinalIgnoreCase)) pins.Add(id);
        }

        return pins;
    }

    public static string Greeting(DateTime now) => now.Hour switch { >= 5 and < 12 => "Bom dia", >= 12 and < 18 => "Boa tarde", _ => "Boa noite" };

    /// <summary>Semanas do mês, de segunda a domingo, com zero nos espaços vazios.</summary>
    public static IReadOnlyList<int> Month(int year, int month)
    {
        var before = ((int)new DateOnly(year, month, 1).DayOfWeek + 6) % 7;
        var days = DateTime.DaysInMonth(year, month);
        return [.. Enumerable.Range(0, (before + days + 6) / 7 * 7).Select(i => i - before + 1).Select(d => d >= 1 && d <= days ? d : 0)];
    }

    /// <summary>Minúsculas e sem acentos: "área" e "area" são a mesma pesquisa.</summary>
    public static string Normalize(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return plain.ToString();
    }
}
