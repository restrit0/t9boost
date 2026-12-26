using System.Globalization;

namespace T9Boost.Core.Glass;

public enum TrayPlacement
{
    /// <summary>Bandeja no canto direito da tela, longe da barra.</summary>
    Corner,

    /// <summary>Bandeja ao lado da barra, separada por um espaço.</summary>
    Beside,
}

/// <summary>Um ajuste numérico da barra, com os limites que valem na tela, na gravação e no pedido ao processo administrativo.</summary>
public readonly record struct DockRange(int Minimum, int Maximum, int Default)
{
    public bool Contains(int value) => value >= Minimum && value <= Maximum;
    public int Clamp(int value) => Math.Clamp(value, Minimum, Maximum);
}

/// <summary>Barra de tarefas flutuante. É a barra do próprio Windows, com outra forma: nada nela é imitado. Medidas em pixels lógicos.</summary>
public sealed record DockSettings
{
    public static readonly DockRange HeightRange = new(40, 72, 52), IconRange = new(16, 40, 28), SpacingRange = new(8, 32, 18), OpacityRange = new(20, 100, 45),
        BlurRange = new(0, 60, 18), RadiusRange = new(0, 36, 18), BottomRange = new(0, 24, 8), TrayGapRange = new(4, 60, 12);

    /// <summary>Desligada, a barra continua inteira, só com a transparência.</summary>
    public bool Enabled { get; init; } = true;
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

    /// <summary>Preferências vindas de fora destes limites voltam para dentro deles. O ícone nunca passa da altura da barra.</summary>
    public DockSettings Normalize()
    {
        var height = HeightRange.Clamp(Height);
        return this with
        {
            Height = height, IconSize = Math.Min(IconRange.Clamp(IconSize), height - 12), Spacing = SpacingRange.Clamp(Spacing), Opacity = OpacityRange.Clamp(Opacity), Blur = BlurRange.Clamp(Blur),
            Radius = Math.Min(RadiusRange.Clamp(Radius), height / 2), Bottom = BottomRange.Clamp(Bottom), TrayGap = TrayGapRange.Clamp(TrayGap), Tray = Enum.IsDefined(Tray) ? Tray : TrayPlacement.Corner,
        };
    }

    private const string Prefix = "dock";

    /// <summary>Pedido em uma palavra, para o processo administrativo. Só números dentro dos limites e opções conhecidas.</summary>
    public string ToToken()
    {
        var d = Normalize();
        return string.Join('-', new[] { Prefix, d.Tray.ToString() }.Concat(new[] { d.Height, d.IconSize, d.Spacing, d.Opacity, d.Blur, d.Radius, d.Bottom, d.TrayGap }.Select(v => v.ToString(CultureInfo.InvariantCulture))));
    }

    public static DockSettings? FromToken(string token)
    {
        var fields = token.Split('-');
        if (fields.Length != 10 || fields[0] != Prefix || !Enum.GetNames<TrayPlacement>().Contains(fields[1])) return null;
        var values = new int[8];
        for (var i = 0; i < values.Length; i++)
            if (!int.TryParse(fields[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return null;
        var dock = new DockSettings { Tray = Enum.Parse<TrayPlacement>(fields[1]), Height = values[0], IconSize = values[1], Spacing = values[2], Opacity = values[3], Blur = values[4], Radius = values[5], Bottom = values[6], TrayGap = values[7] };
        return dock.Normalize() == dock ? dock : null;
    }
}

/// <summary>
/// Estilos que dão à barra do Windows a forma de dock. Partem dos temas DockLike e WindowGlass (Split) do Windows 11 Taskbar Styler, sem
/// as trocas de fonte, textos e ícones deles. Em versões novas do Windows a bandeja fica dentro da própria barra; nas demais, fora. Os
/// estilos medem isso na hora e servem para as duas.
/// </summary>
internal static class DockStyles
{
    /// <summary>Folga acima da barra e nas pontas dela.</summary>
    private const int Top = 4, Padding = 8;

    private const string Vertical = "taskbarDock==`vertical`";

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

    public static IEnumerable<string> Constants(DockSettings dock, bool resized)
    {
        // A cor vem do tema do Windows e acompanha o claro e o escuro. A borda clara de cima dá a leitura de vidro.
        yield return FormattableString.Invariant($"T9Dock=<WindhawkBlur BlurAmount=\"{dock.Blur}\" TintColor=\"{{ThemeResource SystemChromeMediumColor}}\" TintOpacity=\"{dock.Opacity / 100.0}\" FallbackColor=\"{{ThemeResource SystemChromeMediumColor}}\"/>");
        yield return "T9Edge=<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0,1\"><GradientStop Color=\"#66FFFFFF\" Offset=\"0\" /><GradientStop Color=\"#26FFFFFF\" Offset=\"0.4\" /><GradientStop Color=\"#1AFFFFFF\" Offset=\"1\" /></LinearGradientBrush>";
        yield return $"T9Inside=(T9TrayInFrame==``?0:({Vertical}?0:1))";
        var side = Side(dock);
        // Início da barra quando a bandeja está dentro dela: centro da tela, sem invadir a bandeja.
        yield return dock.Tray == TrayPlacement.Corner
            ? $"T9Offset=max(min((T9Screen-(T9Items-T9TrayInFrame)-{2 * Padding})/2,T9Screen-T9Items-{2 * Padding + side + 8}),{side})"
            : $"T9Offset=max((T9Screen-T9Items-{2 * Padding + dock.TrayGap})/2,{side})";
    }

    /// <summary>Distância lateral: a mesma de baixo, para a bandeja no canto ficar alinhada.</summary>
    private static int Side(DockSettings dock) => Math.Max(dock.Bottom, 4);

    public static IEnumerable<(string Target, IReadOnlyList<string> Styles)> Build(DockSettings dock, bool resized)
    {
        var (_, above, below, radius) = Measure(dock, resized);
        var side = Side(dock);
        var beside = dock.Tray == TrayPlacement.Beside;
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid@DockingStates", ["Tag=horizontal", "Tag@DockedLeft=vertical", "Tag@DockedRight=vertical", "Tag=>taskbarDock"]);
        yield return (":root > ScrollViewer > ScrollContentPresenter > Border", ["ActualWidth=>T9Screen"]);
        yield return ("SystemTray.SystemTrayFrame", beside ? ["ActualWidth=>T9Tray", "Grid.Column=2"] : ["ActualWidth=>T9Tray"]);
        if (beside)
        {
            // Quatro colunas: as pontas dividem a sobra, e a barra e a bandeja ficam juntas no meio.
            yield return (":root > ScrollViewer > ScrollContentPresenter > Border > Grid",
                ["ColumnDefinitions:=<ColumnDefinitionCollection><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"*\"/></ColumnDefinitionCollection>"]);
        }

        // Largura automática: a barra acompanha a quantidade de aplicativos. O limite deixa o Windows usar o botão de excedentes dele.
        var room = $"T9Screen-(T9Tray==``?240:T9Tray)-{2 * side + dock.TrayGap}";
        yield return ("Taskbar.TaskbarFrame",
        [
            $"Width={{{{{Vertical}?skip():`Auto`}}}}",
            $"HorizontalAlignment={{{{{Vertical}?skip():$T9Inside?`Left`:`Center`}}}}",
            .. beside ? (string[])["Grid.Column=1", $"MaxWidth={{{{$T9Inside?skip():T9Screen==``?skip():max({room},200)}}}}"]
                : [$"Margin={{{{{Vertical}?skip():$T9Inside?0:(T9Tray==``?240:T9Tray)+{side + 8}}}}},0,{{{{$T9Inside?0:(T9Tray==``?240:T9Tray)+{side + 8}}}}},0"],
            $"MinWidth={{{{$T9Inside?$T9Offset+T9Items-T9TrayInFrame+{2 * Padding}:skip()}}}}",
        ]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid",
        [
            $"Margin={{{{{Vertical}?skip():$T9Inside?0:`0,{above},0,{below}`}}}}",
            $"Padding={{{{{Vertical}?skip():$T9Inside?0:`{Padding},0,{Padding},0`}}}}",
        ]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Microsoft.UI.Xaml.Controls.ItemsRepeater#TaskbarFrameRepeater",
            ["Margin={{$T9Inside?0:skip()}},0,0,0", "HorizontalAlignment={{$T9Inside?`Left`:skip()}}", "ActualWidth=>T9Items"]);
        const string repeater = "Microsoft.UI.Xaml.Controls.ItemsRepeater#TaskbarFrameRepeater > ";
        yield return (string.Join(", ", new[] { "Taskbar.ExperienceToggleButton", "Taskbar.TaskListButton", "Taskbar.OverflowToggleButton", "Taskbar.AugmentedEntryPointButton" }.Select(b => repeater + b)),
            [$"Margin={{{{$T9Inside?{Padding}+$T9Offset:skip()}}}},{above},{{{{$T9Inside?-({Padding}+$T9Offset):skip()}}}},{below}"]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid",
        [
            "Background:=$T9Dock", "BorderBrush:=$T9Edge", "BorderThickness=1", $"CornerRadius={radius}",
            $"Margin={{{{$T9Inside?$T9Offset:-{Padding}}}}},{{{{$T9Inside?{above}:0}}}},{{{{$T9Inside?max(T9TrayInFrame-{Padding}-$T9Offset,0):-{Padding}}}}},{{{{$T9Inside?{below}:0}}}}",
        ]);
        yield return ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid > Rectangle#BackgroundFill", ["Visibility=Collapsed"]);
        yield return ("Rectangle#BackgroundStroke", ["Visibility=Collapsed"]);
        yield return ("Taskbar.TaskbarBackground#HoverFlyoutBackgroundControl > Grid > Rectangle#BackgroundFill", ["Fill:=$T9Dock"]);
        yield return ("Border#OverflowFlyoutBackgroundBorder", ["Background:=$T9Dock"]);
        var push = beside ? $"{dock.TrayGap}" : $"max(T9Screen-$T9Offset-T9Items-{2 * Padding + side},{dock.TrayGap})";
        yield return ("Taskbar.TaskbarExtensionElement > ContentPresenter > SystemTray.SystemTrayFrame",
            ["ActualWidth=>T9TrayInFrame", $"Margin={{{{{Vertical}?skip():{Padding}+{push}}}}},0,{{{{{Vertical}?skip():-({push})}}}},0"]);
        yield return ("Taskbar.TaskbarExtensionElement", [$"Margin={{{{$T9Inside?{Padding}+$T9Offset:skip()}}}},0,{{{{$T9Inside?-({Padding}+$T9Offset):skip()}}}},0"]);
        yield return ("StackPanel#SystemTrayFrameGrid, Grid#SystemTrayFrameGrid",
            ["Background:=$T9Dock", "BorderBrush:=$T9Edge", "BorderThickness=1", $"CornerRadius={radius}", $"Margin={(beside ? dock.TrayGap : 0)},{above},{(beside ? 0 : side)},{below}", $"Padding={Padding},0,{Padding / 2},0"]);
    }
}
