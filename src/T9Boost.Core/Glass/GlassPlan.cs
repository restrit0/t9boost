namespace T9Boost.Core.Glass;

/// <param name="IsNumber">No Windhawk instalado, números e opções liga/desliga têm um tipo próprio no registro.</param>
public sealed record GlassSetting(string Name, string Value, bool IsNumber = false);

/// <summary>Um módulo e as configurações exatas que ele recebe.</summary>
public sealed record GlassModulePlan(GlassModule Module, IReadOnlyList<GlassSetting> Settings);

/// <summary>
/// Traduz nível e componentes em configurações que os módulos realmente têm. Os estilos são próprios e mínimos: mudam o fundo e
/// não escondem, movem nem recolorem o conteúdo, para que textos e ícones continuem como no Windows.
/// </summary>
public static class GlassPlan
{
    private const string Brush = "T9Glass";

    /// <param name="dark">Tema dos aplicativos do Windows. O desfoque escuro do Explorador é ilegível no tema claro.</param>
    public static IReadOnlyList<GlassModulePlan> Build(GlassLevel level, IEnumerable<GlassPart> parts, bool dark)
    {
        var chosen = parts.ToHashSet();
        return [.. GlassCatalog.Modules.Where(m => m.Parts.Any(chosen.Contains)).Select(m => new GlassModulePlan(m, Settings(m, level, chosen, dark)))];
    }

    /// <summary>Material do fundo do Explorador. No nível leve é o papel de parede desfocado uma única vez, sem desfoque ao vivo.</summary>
    // No tema claro, o acrílico escurece sobre janelas escuras e apaga os textos secundários: só no nível mais forte, com aviso.
    public static string ExplorerMaterial(GlassLevel level, bool dark) => (level, dark) switch
    {
        (GlassLevel.Light, _) => "mica",
        (GlassLevel.Balanced, false) => "micaAlt",
        (GlassLevel.Intense, true) => "acrylicblur",
        _ => "acrylic",
    };

    /// <summary>A cor é forte o bastante para o texto do Windows continuar legível até sobre uma janela toda branca ou toda preta.</summary>
    public static (int Blur, double Tint) Strength(GlassLevel level) => level switch { GlassLevel.Light => (6, 0.75), GlassLevel.Balanced => (15, 0.62), _ => (30, 0.48) };

    private static List<GlassSetting> Settings(GlassModule module, GlassLevel level, HashSet<GlassPart> parts, bool dark)
    {
        var settings = new List<GlassSetting>();
        void Set(string name, string value) => settings.Add(new(name, value));
        void SetNumber(string name, int value) => settings.Add(new(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture), IsNumber: true));
        if (module == GlassCatalog.Menus)
        {
            Set("materialsAndTint.backgroundEffect", "acrylic");
            Set("materialsAndTint.theme", "auto");
            SetNumber("materialsAndTint.matchMenuForeground", 1);
            SetNumber("materialsAndTint.tintOpacity", level switch { GlassLevel.Light => 70, GlassLevel.Balanced => 60, _ => 50 });
            Set("materialsAndTint.lightTint", "#F5F5F5");
            Set("materialsAndTint.darkTint", "#202020");
            SetNumber("hoverHighlight.highlightOpacity", 28);
            Set("hoverHighlight.highlightColor", "auto");
            SetNumber("hoverHighlight.highlightRadius", 4);
            SetNumber("hoverHighlight.alignUahHighlight", 1);
            Set("hoverHighlight.selectionFade", "instant"); // Sem animações adicionais.
            Set("cornerStyle", "small");
            SetNumber("hideMenuBorder", 1);
            foreach (var name in new[] { "styleWindowMenu", "styleFileInfoTips", "styleNavigationTooltips", "styleStatusBarTooltips", "repairIcons", "removeIconBackground" }) SetNumber(name, 1);
            return settings;
        }

        Set("theme", "");
        if (module == GlassCatalog.Explorer) Set("backgroundTranslucentEffect", ExplorerMaterial(level, dark));
        else Set("styleConstants[0]", $"{Brush}={BrushFor(level)}");
        // Sem disputa: se outro programa de personalização usar o mesmo recurso do Windows, ele não é bloqueado nem aparece um aviso.
        if (module == GlassCatalog.Explorer || module == GlassCatalog.Taskbar) Set("xamlDiagnosticsHandling", "allow");
        var index = 0;
        foreach (var (target, style) in module.Parts.Where(parts.Contains).SelectMany(Styles))
        {
            Set($"controlStyles[{index}].target", target);
            Set($"controlStyles[{index}].styles[0]", style);
            index++;
        }

        return settings;
    }

    private static string BrushFor(GlassLevel level)
    {
        var (blur, tint) = Strength(level);
        // As cores vêm do tema do Windows: acompanham o claro e o escuro. Com economia de bateria, o próprio Windows usa a cor sólida.
        return FormattableString.Invariant($"<WindhawkBlur BlurAmount=\"{blur}\" TintColor=\"{{ThemeResource SystemChromeMediumColor}}\" TintOpacity=\"{tint}\" FallbackColor=\"{{ThemeResource SystemChromeMediumColor}}\"/>");
    }

    private static IEnumerable<(string Target, string Style)> Styles(GlassPart part) => part switch
    {
        GlassPart.Explorer =>
        [
            ("FileExplorerExtensions.CommandBarControl_Wave1 > Grid, Grid#CommandBarControlRootGrid", "Background=Transparent"),
            ("CommandBar#FileExplorerCommandBar", "Background=Transparent"),
            ("Grid#NavigationBarControlGrid", "Background=Transparent"),
            ("Grid#HomeViewRootGrid", "Background=Transparent"),
            ("FileExplorerExtensions.GalleryViewControl#GalleryViewControl > Grid", "Background=Transparent"),
            ("Microsoft.UI.Xaml.Controls.Grid#GalleryRootGrid", "Background=Transparent"),
            ("Grid#DetailsViewControlRootGrid", "Background=Transparent"),
            ("StackPanel#DetailsViewThumbnail > Grid", "Background=Transparent"),
            ("TabViewItem > Grid#LayoutRoot > Canvas > Microsoft.UI.Xaml.Shapes.Path#SelectedBackgroundPath", "Fill=#40808080"),
        ],
        GlassPart.Taskbar =>
        [
            ("Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid > Rectangle#BackgroundFill", $"Fill:=${Brush}"),
            ("Taskbar.TaskbarBackground#HoverFlyoutBackgroundControl > Grid > Rectangle#BackgroundFill", $"Fill:=${Brush}"),
            ("Rectangle#BackgroundStroke", "Visibility=Collapsed"),
            ("Border#OverflowFlyoutBackgroundBorder", $"Background:=${Brush}"),
        ],
        GlassPart.StartMenu =>
        [
            ("Border#AcrylicBorder", $"Background:=${Brush}"),
            ("Border#AcrylicOverlay", "Visibility=Collapsed"),
            ("Border#AppBorder, Border#AccentAppBorder", $"Background:=${Brush}"),
            ("Border#LayerBorder, Border#AccentLayerBorder", "Visibility=Collapsed"),
        ],
        GlassPart.Notifications =>
        [
            ("Grid#NotificationCenterGrid", $"Background:=${Brush}"),
            ("Grid#CalendarCenterGrid", $"Background:=${Brush}"),
            ("ScrollViewer#CalendarControlScrollViewer", "Background=Transparent"),
            ("Border#CalendarHeaderMinimizedOverlay", "Background=Transparent"),
            ("ActionCenter.FocusSessionControl#FocusSessionControl > Grid#FocusGrid", "Background=Transparent"),
            ("Border#ToastBackgroundBorder, Border#ToastBackgroundBorder2", $"Background:=${Brush}"),
        ],
        GlassPart.QuickSettings =>
        [
            ("Grid#ControlCenterRegion", $"Background:=${Brush}"),
            ("Windows.UI.Xaml.Controls.Grid#MediaTransportControlsRegion", $"Background:=${Brush}"),
            ("Windows.UI.Xaml.Controls.Grid#L1Grid > Border", "Background=Transparent"),
            ("Grid#MediaTransportControlsRoot", "Background=Transparent"),
            ("ContentPresenter#PageContent", "Background=Transparent"),
            ("ContentPresenter#PageContent > Grid > Border", "Background=Transparent"),
            ("QuickActions.ControlCenter.AccessibleWindow#PageWindow > ContentPresenter > Grid#FullScreenPageRoot", "Background=Transparent"),
            ("QuickActions.ControlCenter.AccessibleWindow#PageWindow > ContentPresenter > Grid#FullScreenPageRoot > ContentPresenter#PageHeader", "Background=Transparent"),
        ],
        _ => [],
    };

    /// <summary>Resumo curto do pedido, para o processo administrativo. Só valores fechados: nada de caminhos ou textos livres.</summary>
    public static IReadOnlyList<string> ToTokens(GlassLevel level, IEnumerable<GlassPart> parts, bool dark) => [level.ToString(), dark ? "dark" : "light", .. parts.Distinct().Order().Select(p => p.ToString())];

    public static IReadOnlyList<GlassModulePlan>? FromTokens(IReadOnlyList<string> tokens)
    {
        if (tokens.Count < 3 || !Enum.GetNames<GlassLevel>().Contains(tokens[0]) || tokens[1] is not ("dark" or "light")) return null;
        var parts = tokens.Skip(2).ToList();
        if (parts.Any(p => !Enum.GetNames<GlassPart>().Contains(p)) || parts.Distinct().Count() != parts.Count) return null;
        return Build(Enum.Parse<GlassLevel>(tokens[0]), parts.Select(Enum.Parse<GlassPart>), tokens[1] == "dark");
    }
}
