namespace T9Boost.Core.Glass;

/// <param name="IsNumber">No Windhawk instalado, números e opções liga/desliga têm um tipo próprio no registro.</param>
public sealed record GlassSetting(string Name, string Value, bool IsNumber = false);

/// <summary>Um módulo e as configurações exatas que ele recebe.</summary>
public sealed record GlassModulePlan(GlassModule Module, IReadOnlyList<GlassSetting> Settings);

/// <summary>
/// Traduz as preferências em configurações que os módulos realmente têm. Os estilos são próprios e mínimos: mudam o fundo e, na barra,
/// a forma e os botões que o usuário quis esconder. O conteúdo continua como no Windows.
/// </summary>
public static class GlassPlan
{
    private const string Brush = "T9Glass";

    /// <summary>Aumente quando o mesmo pedido passar a gerar outra configuração: quem atualiza recebe a nova na próxima abertura.</summary>
    public const int Revision = 4;

    /// <summary>Fundo transparente para a cor da barra, aplicada por <see cref="FolderFill"/>. Sem o T9Boost aberto, fica o vidro escuro do módulo.</summary>
    private const string FollowingMaterial = "acrylicblur";

    /// <param name="dark">Tema dos aplicativos do Windows. O desfoque escuro do Explorador é ilegível no tema claro.</param>
    /// <summary>Opacidade e desfoque da barra correspondentes a uma intensidade.</summary>
    public static DockSettings WithStrength(DockSettings dock, GlassLevel level)
    {
        var (blur, tint) = Strength(level);
        return dock with { Blur = DockSettings.BlurRange.Clamp((int)blur), Opacity = DockSettings.OpacityRange.Clamp((int)Math.Round(tint * 100)) };
    }

    /// <param name="dock">Forma e fundo da barra; nulo usa a barra inteira na intensidade do nível.</param>
    /// <param name="resized">Falso quando o módulo de altura não funciona nesta versão do Windows: a barra flutua na altura normal.</param>
    public static IReadOnlyList<GlassModulePlan> Build(GlassLevel level, IEnumerable<GlassPart> parts, bool dark, DockSettings? dock = null, bool resized = true)
    {
        var chosen = parts.ToHashSet();
        // Sem ajuste próprio, como nos pedidos de versões antigas, a barra inteira segue a intensidade.
        dock = chosen.Contains(GlassPart.Taskbar) ? (dock ?? new DockSettings().Preset(TaskbarMode.Glass, level)).Normalize() : null;
        resized &= dock is { Enabled: true };
        return [.. GlassCatalog.Modules.Where(m => m.Parts.Any(chosen.Contains) && (m != GlassCatalog.TaskbarSize || resized) && (m != GlassCatalog.TaskbarZoom || dock is { Zoom: > 0 })).Select(m => new GlassModulePlan(m, Settings(m, level, chosen, dark, dock, resized)))];
    }

    /// <summary>A pasta comum trocada: só os ícones da biblioteca do Windows em que ela mora, e sem a prévia do conteúdo por cima.</summary>
    /// <param name="library">Biblioteca só de ícones montada pelo T9Boost.</param>
    /// <param name="explorer">A mesma coisa para o ícone do próprio Explorador, que aparece na barra. Nulo o deixa como está.</param>
    public static GlassModulePlan FolderIcons(string library, string? explorer = null) => new(GlassCatalog.FolderIcons,
    [
        new("iconTheme", ""), new("disableThumbnails", "1", IsNumber: true), new("allResourceRedirect", "0", IsNumber: true),
        new("redirectionResourcePaths[0].original", @"%SystemRoot%\System32\imageres.dll"), new("redirectionResourcePaths[0].redirect", library),
        .. explorer is null ? Array.Empty<GlassSetting>() : [new("redirectionResourcePaths[1].original", @"%SystemRoot%\explorer.exe"), new("redirectionResourcePaths[1].redirect", explorer)],
    ]);

    /// <summary>Material do Explorador quando ele não acompanha a barra. No nível leve é o papel de parede desfocado uma única vez, sem desfoque ao vivo.</summary>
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

    private static List<GlassSetting> Settings(GlassModule module, GlassLevel level, HashSet<GlassPart> parts, bool dark, DockSettings? dock, bool resized)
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

        if (module == GlassCatalog.TaskbarSize)
        {
            SetNumber("TaskbarHeight", DockStyles.Measure(dock!, resized).Total);
            SetNumber("IconSize", dock!.IconSize);
            SetNumber("TaskbarButtonWidth", dock.IconSize + dock.Spacing);
            // O Windows encolhe os ícones quando a barra enche, se essa opção dele estiver ligada.
            SetNumber("IconSizeSmall", Math.Min(dock.IconSize, 16));
            SetNumber("TaskbarButtonWidthSmall", Math.Min(dock.IconSize, 16) + dock.Spacing);
            return settings;
        }

        if (module == GlassCatalog.TaskbarZoom)
        {
            SetNumber("maxScale", DockStyles.Scale(dock!, resized));
            // Alcança os dois vizinhos de cada lado, como na Dock do Mac.
            SetNumber("effectRadius", DockStyles.Pitch(dock!, resized).Button * 5 / 2);
            // O relógio e os ícones da bandeja ficam parados. Os programas usam o desenho grande deles, e não o pequeno esticado.
            foreach (var (name, value) in new[] { ("animateSystemButtons", 1), ("animateTray", 0), ("trayTextHD", 0), ("enlargeNotificationIcons", 0), ("magnify", 1), ("hdAppIcons", 1) }) SetNumber(name, value);
            return settings;
        }

        Set("theme", "");
        if (module == GlassCatalog.Explorer) Set("backgroundTranslucentEffect", dock is null ? ExplorerMaterial(level, dark) : FollowingMaterial);
        else if (module != GlassCatalog.Taskbar) Set("styleConstants[0]", $"{Brush}={BrushFor(level)}");
        // Sem disputa: se outro programa de personalização usar o mesmo recurso do Windows, ele não é bloqueado nem aparece um aviso.
        if (module == GlassCatalog.Explorer || module == GlassCatalog.Taskbar) Set("xamlDiagnosticsHandling", "allow");
        var styles = module == GlassCatalog.Taskbar ? DockStyles.Build(dock!, resized) : module.Parts.Where(parts.Contains).SelectMany(Styles).Select(s => (s.Target, (IReadOnlyList<string>)[s.Style]));
        if (module == GlassCatalog.Taskbar)
        {
            foreach (var (constant, i) in DockStyles.Constants(dock!).Select((c, i) => (c, i))) Set($"styleConstants[{i}]", constant);
            if (dock!.Enabled) SetNumber("clickThroughTaskbar", 1); // O que está em volta da barra continua clicável.
        }

        foreach (var ((target, lines), index) in styles.Select((s, i) => (s, i)))
        {
            Set($"controlStyles[{index}].target", target);
            for (var i = 0; i < lines.Count; i++) Set($"controlStyles[{index}].styles[{i}]", lines[i]);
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

    private const string OriginalHeight = "original-height";

    /// <summary>Resumo curto do pedido, para o processo administrativo. Só valores fechados: nada de caminhos ou textos livres.</summary>
    public static IReadOnlyList<string> ToTokens(GlassLevel level, IEnumerable<GlassPart> parts, bool dark, DockSettings? dock = null, bool resized = true)
    {
        var chosen = parts.Distinct().Order().ToList();
        var shape = chosen.Contains(GlassPart.Taskbar) && dock is not null ? resized ? [dock.ToToken()] : (string[])[dock.ToToken(), OriginalHeight] : [];
        return [level.ToString(), dark ? "dark" : "light", .. chosen.Select(p => p.ToString()), .. shape];
    }

    public static IReadOnlyList<GlassModulePlan>? FromTokens(IReadOnlyList<string> tokens, bool resized = true)
    {
        if (tokens.Count < 3 || !Enum.GetNames<GlassLevel>().Contains(tokens[0]) || tokens[1] is not ("dark" or "light")) return null;
        var parts = tokens.Skip(2).ToList();
        if (parts[^1] == OriginalHeight)
        {
            resized = false;
            parts.RemoveAt(parts.Count - 1);
            if (parts.Count == 0 || DockSettings.FromToken(parts[^1]) is null) return null;
        }

        var dock = DockSettings.FromToken(parts[^1]);
        if (dock is not null) parts.RemoveAt(parts.Count - 1);
        if (parts.Count == 0 || parts.Any(p => !Enum.GetNames<GlassPart>().Contains(p)) || parts.Distinct().Count() != parts.Count) return null;
        if (dock is not null && !parts.Contains(nameof(GlassPart.Taskbar))) return null;
        return Build(Enum.Parse<GlassLevel>(tokens[0]), parts.Select(Enum.Parse<GlassPart>), tokens[1] == "dark", dock, resized);
    }
}
