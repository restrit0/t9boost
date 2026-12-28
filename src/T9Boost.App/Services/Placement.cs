using T9Boost.App.Widgets;
using T9Boost.App.ViewModels;
using T9Boost.Core.Performance;
using T9Boost.Core.Widgets;

namespace T9Boost.App.Services;

/// <summary>Ajustes de posição que os widgets e o painel dividem, para as duas páginas mostrarem o mesmo.</summary>
internal static class Placement
{
    public static IReadOnlyList<Choice<ScreenCorner>> Corners { get; } =
    [
        new("Superior esquerdo", ScreenCorner.TopLeft), new("Superior, no centro", ScreenCorner.Top), new("Superior direito", ScreenCorner.TopRight),
        new("Esquerda, no meio", ScreenCorner.Left), new("Centro da tela", ScreenCorner.Center), new("Direita, no meio", ScreenCorner.Right),
        new("Inferior esquerdo", ScreenCorner.BottomLeft), new("Inferior, no centro", ScreenCorner.Bottom), new("Inferior direito", ScreenCorner.BottomRight),
        new("Livre, onde eu soltar", ScreenCorner.Free),
    ];

    public static void SetMagnetic(AppServices services, bool on) => services.Settings.Update(s => s with { Placement = s.Placement with { Magnetic = on } });

    /// <summary>As posições livres são proporções da área em uso: ao trocar de área, são recalculadas para nada sair do lugar.</summary>
    public static void SetWholeScreen(AppServices services, bool on)
    {
        if (services.Settings.Current.Placement.WholeScreen == on) return;
        var place = services.Settings.Current.Placement with { WholeScreen = on };
        var screens = Screens.For(place);
        var widgets = services.Widgets.Windows.Values.Select(w => (w.Kind, w.Bounds)).Where(w => w.Bounds.Width > 0).ToList();
        services.Settings.Update(s =>
        {
            var overlay = s.Overlay;
            if (overlay.Corner == ScreenCorner.Free && services.Overlay.Window?.Bounds is { } b) overlay = OverlayPlacement.Drop(overlay, screens, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top, magnetic: false);
            var desktop = widgets.Aggregate(s.Desktop, (now, w) => now.With(w.Kind, look => WidgetPlacement.Drop(look, screens, w.Bounds.Left, w.Bounds.Top, w.Bounds.Width, w.Bounds.Height)));
            return s with { Placement = place, Overlay = overlay, Desktop = desktop };
        });
    }
}
