using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Cursors;
using T9Boost.Core.Glass;
using T9Boost.Core.Widgets;

namespace T9Boost.Core.Experience;

public enum ExperienceProfile
{
    /// <summary>Máxima fidelidade: vidro intenso, dock, widgets e cursor.</summary>
    Full,

    /// <summary>Vidro leve no Windows e desfoque nas superfícies do T9Boost.</summary>
    Balanced,

    /// <summary>Só as superfícies do T9Boost, sem desfoque e sem o Windhawk.</summary>
    Lite,
}

public enum CornerAction
{
    None,
    MissionControl,
    ShowDesktop,
    Spotlight,
    ControlCenter,
    Notifications,
    Widgets,
    OpenT9Boost,
    ScreenSaver,
    Lock,
}

/// <summary>O vidro das superfícies do próprio T9Boost: barra superior, central de controle e pesquisa.</summary>
public sealed record SurfaceSettings
{
    /// <summary>Cor sobre o fundo. Em 0, a superfície é transparente; os textos nunca mudam de opacidade.</summary>
    public int Opacity { get; init; } = 45;

    /// <summary>Desfoque do que está atrás. Em 0, nada é capturado nem desfocado.</summary>
    public int Blur { get; init; } = 24;
    public int Reflection { get; init; } = 60;
    public int Shadow { get; init; } = 45;
    public int Radius { get; init; } = 24;

    /// <summary>Entrada e saída suaves. A opção do Windows de reduzir animações sempre vale.</summary>
    public bool Animations { get; init; } = true;

    public SurfaceSettings Normalize() => this with { Opacity = Percent(Opacity), Blur = Math.Clamp(Blur, 0, 60), Reflection = Percent(Reflection), Shadow = Percent(Shadow), Radius = Math.Clamp(Radius, 0, 36) };
    internal static int Percent(int value) => Math.Clamp(value, 0, 100);
}

public sealed record MenuBarSettings
{
    public bool Enabled { get; init; } = true;
    public bool AutoHide { get; init; }
    public bool AllMonitors { get; init; }

    /// <summary>Opacidade própria: no macOS Tahoe a barra é quase invisível.</summary>
    public int Opacity { get; init; } = 12;

    /// <summary>Menus dos programas que usam o menu clássico do Windows.</summary>
    public bool AppMenus { get; init; } = true;
    public bool ShowSystem { get; init; }
    public bool ShowDate { get; init; } = true;

    public MenuBarSettings Normalize() => this with { Opacity = SurfaceSettings.Percent(Opacity) };
}

public sealed record SpotlightSettings
{
    public bool Enabled { get; init; } = true;
    public string Hotkey { get; init; } = "Alt+Space";
    public bool Files { get; init; } = true;

    /// <summary>Procura também dentro dos arquivos, se o índice do Windows tiver o conteúdo deles.</summary>
    public bool Contents { get; init; }
    public bool KeepHistory { get; init; } = true;
    public IReadOnlyList<string> History { get; init; } = [];

    public const int HistoryLimit = 12;

    public SpotlightSettings Remember(string text)
    {
        text = text.Trim();
        return !KeepHistory || text.Length < 2 ? this : this with { History = [.. History.Where(h => !h.Equals(text, StringComparison.CurrentCultureIgnoreCase)).Prepend(text).Take(HistoryLimit)] };
    }
}

public sealed record HotCornerSettings
{
    public CornerAction TopLeft { get; init; }
    public CornerAction TopRight { get; init; }
    public CornerAction BottomLeft { get; init; }
    public CornerAction BottomRight { get; init; }

    public bool Any => (TopLeft, TopRight, BottomLeft, BottomRight) != default;
    public HotCornerSettings Normalize() => new() { TopLeft = Known(TopLeft), TopRight = Known(TopRight), BottomLeft = Known(BottomLeft), BottomRight = Known(BottomRight) };
    private static CornerAction Known(CornerAction action) => Enum.IsDefined(action) ? action : CornerAction.None;
}

/// <summary>O que a experiência completa ligou. Ao desligá-la, só isso é desfeito: o que o usuário já usava continua.</summary>
[Flags]
public enum ExperienceParts
{
    None = 0,
    Glass = 1,
    Widgets = 2,
    Cursor = 4,
}

public sealed record ExperienceSettings
{
    public bool Enabled { get; init; }
    public ExperienceProfile Profile { get; init; } = ExperienceProfile.Balanced;
    public SurfaceSettings Surface { get; init; } = new();
    public MenuBarSettings MenuBar { get; init; } = new();
    public SpotlightSettings Spotlight { get; init; } = new();
    public bool ControlCenter { get; init; } = true;
    public string ControlCenterHotkey { get; init; } = "Ctrl+Alt+C";
    public HotCornerSettings Corners { get; init; } = new();
    public ExperienceParts Started { get; init; }
    public IReadOnlyList<ExperienceTheme> Saved { get; init; } = [];

    /// <summary>Ponto de partida de cada perfil para as superfícies do T9Boost. Atalhos, cantos e opções de conteúdo são mantidos.</summary>
    public ExperienceSettings With(ExperienceProfile profile) => this with
    {
        Profile = profile,
        Surface = profile switch
        {
            ExperienceProfile.Full => new() { Opacity = 30, Blur = 32, Reflection = 80, Shadow = 55, Radius = 28 },
            ExperienceProfile.Balanced => new(),
            _ => new() { Opacity = 94, Blur = 0, Reflection = 25, Shadow = 0, Radius = 16, Animations = false },
        },
        MenuBar = MenuBar with { Opacity = profile switch { ExperienceProfile.Full => 6, ExperienceProfile.Balanced => 12, _ => 85 } },
    };

    public ExperienceSettings Normalize() => this with
    {
        Profile = Enum.IsDefined(Profile) ? Profile : ExperienceProfile.Balanced,
        Surface = Surface.Normalize(), MenuBar = MenuBar.Normalize(), Corners = Corners.Normalize(),
        // A mesma lista é mantida quando cabe: uma nova faria toda gravação parecer uma mudança.
        Spotlight = Spotlight.History.Count <= SpotlightSettings.HistoryLimit ? Spotlight : Spotlight with { History = [.. Spotlight.History.Take(SpotlightSettings.HistoryLimit)] },
    };
}

/// <summary>
/// Uma aparência que pode ser guardada e levada para outro computador. Não carrega nada pessoal: cidade, anotações, histórico de pesquisa e
/// cursores importados ficam de fora.
/// </summary>
public sealed record ExperienceTheme
{
    public const int CurrentVersion = 1, MaximumBytes = 256 * 1024, MaximumSaved = 20;

    public int Version { get; init; } = CurrentVersion;
    public string Name { get; init; } = "";
    public ExperienceProfile Profile { get; init; }
    public SurfaceSettings Surface { get; init; } = new();
    public MenuBarSettings MenuBar { get; init; } = new();
    public HotCornerSettings Corners { get; init; } = new();
    public bool Glass { get; init; }
    public GlassLevel GlassLevel { get; init; }
    public IReadOnlyList<GlassPart> GlassParts { get; init; } = [];
    public DockSettings Dock { get; init; } = new();
    public bool Widgets { get; init; }
    public IReadOnlyList<WidgetEntry> WidgetLooks { get; init; } = [];
    public bool Cursor { get; init; }
    public CursorStyle CursorStyle { get; init; }
    public int? CursorSize { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, ThemeJson.Default.ExperienceTheme);

    /// <summary>Um arquivo de fora só traz números e opções conhecidas, sempre trazidos para dentro dos limites.</summary>
    /// <returns>Nulo quando o arquivo não é um tema do T9Boost.</returns>
    public static ExperienceTheme? Parse(string json)
    {
        try
        {
            if (json.Length > MaximumBytes || JsonSerializer.Deserialize(json, ThemeJson.Default.ExperienceTheme) is not { Version: CurrentVersion } theme) return null;
            return theme.Normalize();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public ExperienceTheme Normalize()
    {
        var name = new string([.. (Name ?? "").Where(c => !char.IsControl(c)).Take(40)]).Trim();
        return this with
        {
            Name = name.Length > 0 ? name : "Tema importado", Profile = Enum.IsDefined(Profile) ? Profile : ExperienceProfile.Balanced,
            Surface = (Surface ?? new()).Normalize(), MenuBar = (MenuBar ?? new()).Normalize(), Corners = (Corners ?? new()).Normalize(), Dock = (Dock ?? new()).Normalize(),
            GlassLevel = Enum.IsDefined(GlassLevel) ? GlassLevel : GlassLevel.Light, GlassParts = [.. (GlassParts ?? []).Where(Enum.IsDefined).Distinct().Order()],
            WidgetLooks = [.. (WidgetLooks ?? []).Where(w => w?.Look is not null && Enum.IsDefined(w.Kind)).DistinctBy(w => w.Kind).Select(w => w with { Look = w.Look.Normalize() with { Monitor = "" } })],
            CursorStyle = Enum.IsDefined(CursorStyle) ? CursorStyle : CursorStyle.Windows,
            CursorSize = CursorSize is { } size ? Math.Clamp(size, CursorSettings.MinimumSize, CursorSettings.MaximumSize) : null,
        };
    }
}

public sealed record WidgetEntry(WidgetKind Kind, WidgetSettings Look);

[JsonSerializable(typeof(ExperienceTheme))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = true)]
internal sealed partial class ThemeJson : JsonSerializerContext;
