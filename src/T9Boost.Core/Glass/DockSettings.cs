using System.Globalization;

namespace T9Boost.Core.Glass;

public enum TrayPlacement
{
    /// <summary>Bandeja no canto direito da tela, longe da barra.</summary>
    Corner,

    /// <summary>Bandeja ao lado da barra, separada por um espaço.</summary>
    Beside,
}

/// <summary>Pontos de partida da barra. "Original do Windows" não aparece aqui: é a barra fora dos componentes escolhidos.</summary>
public enum TaskbarMode
{
    /// <summary>Flutuante e centralizada, com vidro.</summary>
    Dock,

    /// <summary>Flutuante, escura e lisa, também no tema claro.</summary>
    DarkDock,

    /// <summary>Flutuante, sem fundo e sem os botões do sistema.</summary>
    IconsOnly,

    /// <summary>Sem fundo nenhum.</summary>
    Transparent,

    /// <summary>De ponta a ponta, com desfoque.</summary>
    Glass,
}

/// <summary>Botões do Windows que podem sair da barra. Continuam disponíveis pelo teclado.</summary>
[Flags]
public enum TaskbarItems
{
    None = 0,
    Search = 1,
    TaskView = 2,
    Widgets = 4,
    ShowDesktop = 8,
    All = Search | TaskView | Widgets | ShowDesktop,
}

/// <summary>Um ajuste numérico da barra, com os limites que valem na tela, na gravação e no pedido ao processo administrativo.</summary>
public readonly record struct DockRange(int Minimum, int Maximum, int Default)
{
    public bool Contains(int value) => value >= Minimum && value <= Maximum;
    public int Clamp(int value) => Math.Clamp(value, Minimum, Maximum);
}

/// <summary>Forma e fundo da barra de tarefas. É a barra do próprio Windows: nada nela é imitado. Medidas em pixels lógicos.</summary>
public sealed record DockSettings
{
    public static readonly DockRange HeightRange = new(40, 72, 52), IconRange = new(16, 40, 28), SpacingRange = new(8, 32, 18), OpacityRange = new(0, 100, 45),
        BlurRange = new(0, 60, 18), RadiusRange = new(0, 36, 18), BottomRange = new(0, 24, 8), TrayGapRange = new(4, 60, 12),
        SideRange = new(0, 48, 8), PaddingRange = new(0, 24, 8), ZoomRange = new(0, 80, 40);

    public TaskbarMode Mode { get; init; }

    /// <summary>Centralizada e compacta. Desligada, a barra continua de ponta a ponta.</summary>
    public bool Enabled { get; init; } = true;
    public TaskbarItems Hidden { get; init; } = TaskbarItems.Widgets;
    public int Height { get; init; } = HeightRange.Default;
    public int IconSize { get; init; } = IconRange.Default;

    /// <summary>Folga somada à largura de cada ícone.</summary>
    public int Spacing { get; init; } = SpacingRange.Default;
    public int Opacity { get; init; } = OpacityRange.Default;
    public int Blur { get; init; } = BlurRange.Default;
    public int Radius { get; init; } = RadiusRange.Default;
    public int Bottom { get; init; } = BottomRange.Default;
    public TrayPlacement Tray { get; init; } = TrayPlacement.Corner;

    /// <summary>Distância entre a barra e a bandeja quando ela fica ao lado.</summary>
    public int TrayGap { get; init; } = TrayGapRange.Default;

    /// <summary>Distância das laterais da tela e folga entre os ícones e as pontas da barra.</summary>
    public int Side { get; init; } = SideRange.Default;
    public int Padding { get; init; } = PaddingRange.Default;

    /// <summary>Quanto os ícones crescem sob o ponteiro, em porcentagem. Zero desliga e retira o módulo.</summary>
    public int Zoom { get; init; } = ZoomRange.Default;

    /// <summary>Nos modos de dock a forma flutuante faz parte do modo; nos outros, é uma escolha.</summary>
    public static bool IsAlwaysFloating(TaskbarMode mode) => mode is TaskbarMode.Dock or TaskbarMode.DarkDock or TaskbarMode.IconsOnly;

    public bool HasBackground => Opacity > 0 || Blur > 0;

    /// <summary>Cor do fundo: a que o Windows usa na barra em cada tema ou, no dock escuro, sempre o tom dele.</summary>
    internal (byte Red, byte Green, byte Blue) ColorIn(bool dark) => Mode == TaskbarMode.DarkDock ? ((byte)0x0B, (byte)0x0C, (byte)0x10) : dark ? ((byte)0x1F, (byte)0x1F, (byte)0x1F) : ((byte)0xE6, (byte)0xE6, (byte)0xE6);

    /// <summary>O botão de widgets do Windows deixa um vão no meio da barra flutuante; na barra inteira ele fica no canto, como sempre.</summary>
    private static TaskbarItems HiddenIn(TaskbarMode mode) => mode switch { TaskbarMode.IconsOnly => TaskbarItems.All, TaskbarMode.Dock or TaskbarMode.DarkDock => TaskbarItems.Widgets, _ => TaskbarItems.None };

    /// <summary>Troca o ponto de partida. Os ajustes que não fazem parte do modo são mantidos.</summary>
    public DockSettings Preset(TaskbarMode mode, GlassLevel level)
    {
        var hidden = mode == TaskbarMode.IconsOnly || Hidden == HiddenIn(Mode) ? HiddenIn(mode) : Hidden;
        var next = this with { Mode = mode, Enabled = IsAlwaysFloating(mode), Hidden = hidden };
        return mode switch
        {
            TaskbarMode.Transparent or TaskbarMode.IconsOnly => next with { Opacity = 0, Blur = 0 },
            TaskbarMode.DarkDock => next with { Opacity = 88, Blur = 0, Height = 48, IconSize = 26, Spacing = 12, Radius = 14 },
            _ => GlassPlan.WithStrength(Mode == TaskbarMode.DarkDock ? next with { Height = HeightRange.Default, IconSize = IconRange.Default, Spacing = SpacingRange.Default, Radius = RadiusRange.Default } : next, level),
        };
    }

    /// <summary>Preferências vindas de fora destes limites voltam para dentro deles. O ícone nunca passa da altura da barra.</summary>
    public DockSettings Normalize()
    {
        var height = HeightRange.Clamp(Height);
        // Quem escolheu a barra inteira antes de existirem os modos.
        var mode = !Enum.IsDefined(Mode) || (Mode == TaskbarMode.Dock && !Enabled) ? TaskbarMode.Glass : Mode;
        return this with
        {
            Mode = mode, Enabled = Enabled || IsAlwaysFloating(mode), Hidden = Hidden & TaskbarItems.All, Side = SideRange.Clamp(Side), Padding = PaddingRange.Clamp(Padding), Zoom = ZoomRange.Clamp(Zoom),
            Height = height, IconSize = Math.Min(IconRange.Clamp(IconSize), height - 12), Spacing = SpacingRange.Clamp(Spacing), Opacity = OpacityRange.Clamp(Opacity), Blur = BlurRange.Clamp(Blur),
            Radius = Math.Min(RadiusRange.Clamp(Radius), height / 2), Bottom = BottomRange.Clamp(Bottom), TrayGap = TrayGapRange.Clamp(TrayGap), Tray = Enum.IsDefined(Tray) ? Tray : TrayPlacement.Corner,
        };
    }

    private const string Prefix = "dock";

    /// <summary>Pedido em uma palavra, para o processo administrativo. Só números dentro dos limites e opções conhecidas.</summary>
    public string ToToken()
    {
        var d = Normalize();
        return string.Join('-', new[] { Prefix, d.Mode.ToString(), d.Tray.ToString() }.Concat(new[] { d.Enabled ? 1 : 0, (int)d.Hidden, d.Height, d.IconSize, d.Spacing, d.Opacity, d.Blur, d.Radius, d.Bottom, d.TrayGap, d.Side, d.Padding, d.Zoom }.Select(v => v.ToString(CultureInfo.InvariantCulture))));
    }

    public static DockSettings? FromToken(string token)
    {
        var fields = token.Split('-');
        if (fields.Length != 16 || fields[0] != Prefix || !Enum.GetNames<TaskbarMode>().Contains(fields[1]) || !Enum.GetNames<TrayPlacement>().Contains(fields[2])) return null;
        var values = new int[13];
        for (var i = 0; i < values.Length; i++)
            if (!int.TryParse(fields[i + 3], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return null;
        var dock = new DockSettings
        {
            Mode = Enum.Parse<TaskbarMode>(fields[1]), Tray = Enum.Parse<TrayPlacement>(fields[2]), Enabled = values[0] == 1, Hidden = (TaskbarItems)values[1], Height = values[2], IconSize = values[3], Spacing = values[4],
            Opacity = values[5], Blur = values[6], Radius = values[7], Bottom = values[8], TrayGap = values[9], Side = values[10], Padding = values[11], Zoom = values[12],
        };
        return dock.ToToken() == token ? dock : null;
    }
}

/// <summary>
/// Estilos que dão à barra do Windows a forma de dock. Partem dos temas DockLike e WindowGlass (Split) do Windows 11 Taskbar Styler, sem
/// as trocas de fonte, textos e ícones deles. Em versões novas do Windows a bandeja fica dentro da própria barra; nas demais, fora. Os
/// estilos medem isso na hora e servem para as duas.
/// </summary>
public static class DockStyles
{
    /// <summary>Folga acima da barra.</summary>
    private const int Top = 4;

    private const string Vertical = "taskbarDock==`vertical`";

    /// <summary>Bandeja dentro da barra, como nas versões novas do Windows, ou ao lado dela.</summary>
    private const string Inside = "(T9TrayInFrame==``?0:1)";
    private const string TrayWidth = "(T9TrayInFrame==``?T9Tray:T9TrayInFrame)";

    /// <summary>Largura somente dos botões.</summary>
    private const string Own = "(T9Items-(T9TrayInFrame==``?0:T9TrayInFrame))";

    /// <param name="Total">Altura da faixa que o Windows reserva para a barra.</param>
    public readonly record struct Metrics(int Total, int Above, int Below, int Radius);

    /// <param name="resized">Sem o módulo de altura, a barra flutua dentro dos 48 pixels normais do Windows.</param>
    public static Metrics Measure(DockSettings dock, bool resized)
    {
        const int original = 48;
        if (resized) return new(dock.Height + dock.Bottom + Top, Top, dock.Bottom, dock.Radius);
        var below = Math.Min(dock.Bottom, 6);
        return new(original, 2, below, Math.Min(dock.Radius, (original - 2 - below) / 2));
    }

    /// <summary>Largura de cada botão e do ícone dentro dele. Sem o módulo de altura, são as do Windows.</summary>
    public static (int Button, int Icon) Pitch(DockSettings dock, bool resized) => resized ? (dock.IconSize + dock.Spacing, dock.IconSize) : (44, 24);

    /// <summary>
    /// Escala pedida ao módulo. O ícone sob o ponteiro cresce por inteiro e o vizinho, uns 65% disso, sem que um empurre o outro: o limite é os
    /// dois se encostarem.
    /// </summary>
    public static int Scale(DockSettings dock, bool resized)
    {
        const double neighbor = 0.65;
        var (button, icon) = Pitch(dock, resized);
        return Math.Min(100 + dock.Zoom, (int)(100 * ((2.0 * button / icon) - 1 + neighbor) / (1 + neighbor)));
    }

    public static IEnumerable<string> Constants(DockSettings dock)
    {
        yield return "T9Dock=" + Fill(dock, dock.Opacity, dock.Blur);
        // Miniaturas e excedentes abrem sobre outras janelas: sem fundo, ficariam ilegíveis.
        yield return "T9Flyout=" + Fill(dock, Math.Max(dock.Opacity, 60), Math.Max(dock.Blur, 15));
        if (!dock.Enabled) yield break;
        // A borda clara de cima dá a leitura de vidro.
        yield return "T9Edge=" + (dock.HasBackground && dock.Mode != TaskbarMode.DarkDock
            ? "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0,1\"><GradientStop Color=\"#66FFFFFF\" Offset=\"0\" /><GradientStop Color=\"#26FFFFFF\" Offset=\"0.4\" /><GradientStop Color=\"#1AFFFFFF\" Offset=\"1\" /></LinearGradientBrush>"
            : "<SolidColorBrush Color=\"Transparent\"/>");
        int padding = dock.Padding, side = dock.Side;
        // Começo da barra: no centro da tela, sem invadir a bandeja. Ao lado, as duas ficam centralizadas juntas.
        yield return dock.Tray == TrayPlacement.Corner
            ? $"T9Offset=max(min((T9Screen-{Own}-{2 * padding})/2,T9Screen-{Own}-{TrayWidth}-{(2 * padding) + side + 8}),{side})"
            : $"T9Offset=max((T9Screen-{Own}-{TrayWidth}-{(2 * padding) + dock.TrayGap})/2,{side})";
    }

    /// <summary>Só o fundo recebe a opacidade; os ícones ficam sempre inteiros. Sem desfoque, uma cor simples dispensa o trabalho da placa de vídeo.</summary>
    private static string Fill(DockSettings dock, int opacity, int blur)
    {
        if (opacity == 0 && blur == 0) return "<SolidColorBrush Color=\"Transparent\"/>";
        // Fora do modo escuro, a cor vem do tema do Windows e acompanha o claro e o escuro.
        var color = dock.Mode == TaskbarMode.DarkDock ? "#0B0C10" : "{ThemeResource SystemChromeMediumColor}";
        return blur == 0 ? FormattableString.Invariant($"<SolidColorBrush Color=\"{color}\" Opacity=\"{opacity / 100.0}\"/>")
            : FormattableString.Invariant($"<WindhawkBlur BlurAmount=\"{blur}\" TintColor=\"{color}\" TintOpacity=\"{opacity / 100.0}\" FallbackColor=\"{color}\"/>");
    }

    public static IEnumerable<(string Target, IReadOnlyList<string> Styles)> Build(DockSettings dock, bool resized)
    {
        yield return ("Rectangle#BackgroundStroke", ["Visibility=Collapsed"]);
        yield return ("Taskbar.TaskbarBackground#HoverFlyoutBackgroundControl > Grid > Rectangle#BackgroundFill", ["Fill:=$T9Flyout"]);
        yield return ("Border#OverflowFlyoutBackgroundBorder", ["Background:=$T9Flyout"]);
        // Sem o quadro cinza atrás do programa aberto ou sob o ponteiro: o traço embaixo do ícone já mostra quais estão abertos e pisca quando um
        // deles chama. Invisível, e não retirado, para o botão inteiro continuar clicável.
        yield return (ButtonBackground, ["Opacity=0"]);
        // Sobre o fundo escuro, textos e ícones do sistema usam as cores claras mesmo com o Windows no tema claro.
        if (dock.Mode == TaskbarMode.DarkDock) yield return ("Taskbar.TaskbarFrame > Grid#RootGrid, StackPanel#SystemTrayFrameGrid, Grid#SystemTrayFrameGrid", ["RequestedTheme=2"]);
        foreach (var (item, target) in Buttons)
            if (dock.Hidden.HasFlag(item)) yield return (target, ["Visibility=Collapsed"]);
        if (!dock.Enabled)
        {
            yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid > Rectangle#BackgroundFill", ["Fill:=$T9Dock"]);
            yield break;
        }

        foreach (var style in Shape(dock, resized)) yield return style;
    }

    /// <summary>Quadro dos botões de programas e do Iniciar. A caixa de pesquisa tem o próprio e continua com ele.</summary>
    private const string ButtonBackground = "Grid#IconPanel > Border#BackgroundElement, Taskbar.TaskListLabeledButtonPanel > Border#BackgroundElement, Taskbar.TaskListButtonPanel > Border#BackgroundElement, Taskbar.TaskListButtonPanel > Grid > Border#BackgroundElement";

    /// <summary>Os mesmos alvos que a documentação e os temas do módulo usam para esconder botões.</summary>
    private static readonly (TaskbarItems Item, string Target)[] Buttons =
    [
        (TaskbarItems.Search, "Taskbar.SearchBoxButton"),
        // A pesquisa das versões mais novas do Windows é outro controle.
        (TaskbarItems.Search, "Taskbar.TaskbarExtensionElement > ContentPresenter > SearchUx.SearchUI.SearchButtonControl"),
        (TaskbarItems.TaskView, "Taskbar.ExperienceToggleButton#LaunchListButton[AutomationProperties.AutomationId=TaskViewButton]"),
        (TaskbarItems.Widgets, "Taskbar.AugmentedEntryPointButton#AugmentedEntryPointButton"),
        (TaskbarItems.ShowDesktop, "SystemTray.Stack#ShowDesktopStack"),
    ];

    // A moldura da barra fica com a largura que o Windows deu. Encolhê-la, como fazem os temas do módulo, faz o Windows achar que falta
    // espaço e esconder aplicativos no botão de excedentes. Só o fundo e os botões vão para o centro.
    private static IEnumerable<(string Target, IReadOnlyList<string> Styles)> Shape(DockSettings dock, bool resized)
    {
        var (_, above, below, radius) = Measure(dock, resized);
        int padding = dock.Padding, side = dock.Side;
        const string outer = ":root > ScrollViewer > ScrollContentPresenter > Border";
        const string repeater = "Taskbar.TaskbarFrame > Grid#RootGrid > Microsoft.UI.Xaml.Controls.ItemsRepeater#TaskbarFrameRepeater";
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid@DockingStates", ["Tag=horizontal", "Tag@DockedLeft=vertical", "Tag@DockedRight=vertical", "Tag=>taskbarDock"]);
        yield return (outer, ["ActualWidth=>T9Screen"]);
        yield return ("Taskbar.TaskbarFrame", ["ActualWidth=>T9Frame"]);
        yield return (repeater, [$"Margin={{{{{Vertical}?skip():0}}}},0,0,0", $"HorizontalAlignment={{{{{Vertical}?skip():`Left`}}}}", "ActualWidth=>T9Items"]);
        const string shift = "TaskbarFrameRepeater > ";
        yield return (string.Join(", ", new[] { "Taskbar.ExperienceToggleButton", "Taskbar.SearchBoxButton", "Taskbar.TaskListButton", "Taskbar.OverflowToggleButton", "Taskbar.AugmentedEntryPointButton" }.Select(b => "Microsoft.UI.Xaml.Controls.ItemsRepeater#" + shift + b)),
            [$"Margin={{{{{Vertical}?skip():{padding}+$T9Offset}}}},{above},{{{{{Vertical}?skip():-({padding}+$T9Offset)}}}},{below}"]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid",
        [
            "Background:=$T9Dock", "BorderBrush:=$T9Edge", "BorderThickness=1", $"CornerRadius={radius}",
            $"Margin={{{{{Vertical}?0:$T9Offset}}}},{{{{{Vertical}?0:{above}}}}},{{{{{Vertical}?0:max(T9Frame-$T9Offset-{Own}-{2 * padding},0)}}}},{{{{{Vertical}?0:{below}}}}}",
        ]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid > Rectangle#BackgroundFill", ["Visibility=Collapsed"]);
        // Fim da barra até o começo da bandeja.
        var gap = dock.Tray == TrayPlacement.Beside ? $"{dock.TrayGap}" : $"max(T9Screen-$T9Offset-{Own}-{TrayWidth}-{(2 * padding) + side},8)";
        yield return ("Taskbar.TaskbarExtensionElement > ContentPresenter > SystemTray.SystemTrayFrame",
            ["ActualWidth=>T9TrayInFrame", $"Margin={{{{{Vertical}?skip():{padding}+{gap}}}}},0,{{{{{Vertical}?skip():-({padding}+{gap})}}}},0"]);
        yield return ("Taskbar.TaskbarExtensionElement", [$"Margin={{{{{Vertical}?skip():{padding}+$T9Offset}}}},0,{{{{{Vertical}?skip():-({padding}+$T9Offset)}}}},0"]);
        // Fora da barra, a bandeja nasce encostada à direita e recua até o lugar dela.
        var back = $"(T9Screen-T9Tray-$T9Offset-{Own}-{2 * padding}-{gap})";
        yield return (outer + " > Grid > SystemTray.SystemTrayFrame", ["ActualWidth=>T9Tray", $"Margin={{{{{Vertical}?skip():{Inside}?skip():-{back}}}}},0,{{{{{Vertical}?skip():{Inside}?skip():{back}}}}},0"]);
        yield return ("StackPanel#SystemTrayFrameGrid, Grid#SystemTrayFrameGrid",
            ["Background:=$T9Dock", "BorderBrush:=$T9Edge", "BorderThickness=1", $"CornerRadius={radius}", $"Margin=0,{above},0,{below}", $"Padding={padding},0,{padding / 2},0"]);
    }
}
