using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using T9Boost.Core.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>
/// Arrastar com o mouse: muda a ordem dos fixados e, no Painel, a dos jogos e o lado de cada um. Um item da lista de todos os aplicativos também
/// pode ser levado para um dos dois lados. Nada é apagado: soltar fora de uma área não muda nada.
/// </summary>
public sealed partial class StartMenuView
{
    private const double Threshold = 6;
    private object? _grabbed;
    private Point _grabbedAt;
    private Ghost? _ghost;
    private bool _starting;

    private sealed record Landing(bool IsGame, object? Before, Rect Mark);

    internal bool IsDragging => _ghost is not null;

    /// <summary>Imagens de arraste na tela: uma durante o movimento, nenhuma depois.</summary>
    internal int Ghosts => AdornerLayer.GetAdornerLayer(this)?.GetAdorners(this)?.Length ?? 0;

    /// <summary>Solta sem mudar nada. Verdadeiro quando havia um arraste.</summary>
    public bool CancelDrag()
    {
        _grabbed = null;
        if (_ghost is not { } ghost) return false;
        _ghost = null;
        ghost.Dispose();
        if (IsMouseCaptured) ReleaseMouseCapture();
        return true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDrag();
            return;
        }

        var at = e.GetPosition(this);
        if (_ghost is null && _grabbed is not null && (at - _grabbedAt).Length >= Threshold) StartDrag();
        if (_ghost is null) return;
        _ghost.Move(at, LandingAt(at)?.Mark);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource == this) CancelDrag();
    }

    private void Grab(MouseButtonEventArgs e)
    {
        _grabbedAt = e.GetPosition(this);
        _grabbed = !_model.IsPicking && Find<ItemsControl>(this, "Fixed") is not null ? ThingAt(e.OriginalSource) : null;
    }

    private void StartDrag()
    {
        if (_starting || AdornerLayer.GetAdornerLayer(this) is not { } layer) return;
        // O botão embaixo do mouse perde a captura e não conta como clique. Pedir a captura avisa de um movimento na mesma hora: sem a marca,
        // o arraste começaria duas vezes e uma das imagens ficaria na tela.
        _starting = true;
        var captured = CaptureMouse();
        _starting = false;
        if (!captured || _grabbed is null) return;
        _pressed = null;
        HideTip();
        if (_model.IsListing) _model.GoHome(); // Vindo da lista, mostra os lugares onde pode ser solto.
        UpdateLayout();
        var icon = _grabbed switch { StartItem item => item.Icon, StartGameCard card => card.Icon, _ => null };
        _ghost = new(this, layer, icon, All<Button>(this).FirstOrDefault(b => b.IsVisible && ReferenceEquals(b.DataContext, _grabbed)));
    }

    /// <summary>Verdadeiro quando o botão solto terminava um arraste.</summary>
    private bool EndDrag(MouseButtonEventArgs e)
    {
        var (item, landing) = (_grabbed, _ghost is null ? null : LandingAt(e.GetPosition(this)));
        if (!CancelDrag()) return false;
        if (landing is not null && !ReferenceEquals(landing.Before, item)) Land(item, landing);
        FocusSearch();
        return true;
    }

    private void Land(object? item, Landing at)
    {
        switch (item)
        {
            case StartItem app when at.IsGame: _model.AddGame(app, at.Before as StartGameCard); break;
            case StartItem app: _model.Pin(app, at.Before as StartItem); break;
            case StartGameCard card when at.IsGame: _model.MoveGame(card, at.Before as StartGameCard); break;
            case StartGameCard card: _model.PinGame(card, at.Before as StartItem); break;
        }
    }

    /// <summary>Onde o item cairia e o traço que mostra o lugar.</summary>
    private Landing? LandingAt(Point at)
    {
        foreach (var isGame in new[] { false, true })
        {
            if (Find<FrameworkElement>(this, isGame ? "PlayedArea" : "FixedArea") is not { IsVisible: true } area || !PlaceOf(area).Contains(at)) continue;
            if (Find<ItemsControl>(this, isGame ? "Played" : "Fixed") is not { } list) return null;
            if (!isGame && _grabbed is StartGameCard card && _model.ItemOf(card) is null) return null; // Sem atalho no Windows, não há o que fixar.
            var last = Rect.Empty;
            for (var i = 0; i < list.Items.Count; i++)
            {
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement tile) continue;
                last = PlaceOf(tile);
                if (isGame ? at.Y < last.Top + (last.Height / 2) : at.Y < last.Top || (at.Y < last.Bottom && at.X < last.Left + (last.Width / 2)))
                    return new(isGame, list.Items[i], isGame ? new(last.Left + 8, last.Top - 1, Math.Max(0, last.Width - 16), 3) : new(last.Left - 1, last.Top + 10, 3, Math.Max(0, last.Height - 20)));
            }

            if (last.IsEmpty) last = PlaceOf(list) is { Width: > 0 } place ? new(place.Left, place.Top, place.Width, 0) : new(at, new Size(40, 0));
            return new(isGame, null, isGame ? new(last.Left + 8, last.Bottom - 2, Math.Max(0, last.Width - 16), 3) : new(last.Right - 2, last.Top + 10, 3, Math.Max(20, last.Height - 20)));
        }

        return null;
    }

    private Rect PlaceOf(FrameworkElement element) => element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));

    /// <summary>O aplicativo ou o jogo de um quadro ou de uma linha da lista.</summary>
    private static object? ThingAt(object source) =>
        source is DependencyObject o && (Above<Button>(o) ?? (FrameworkElement?)Above<ListBoxItem>(o)) is { DataContext: StartItem or StartGameCard } at ? at.DataContext : null;

    /// <summary>A imagem que acompanha o mouse e o traço do lugar onde ela vai cair.</summary>
    private sealed class Ghost : Adorner, IDisposable
    {
        private const double Size = 48;
        private readonly AdornerLayer _layer;
        private readonly ImageSource? _icon;
        private readonly Button? _source;
        private readonly Brush _accent;
        private Point _at;
        private Rect? _mark;

        public Ghost(StartMenuView view, AdornerLayer layer, ImageSource? icon, Button? source) : base(view)
        {
            (_layer, _icon, _source, _accent, IsHitTestVisible) = (layer, icon, source, (Brush)view.FindResource("Accent"), false);
            if (source is not null) source.Opacity = 0.35;
            layer.Add(this);
        }

        public void Move(Point at, Rect? mark)
        {
            (_at, _mark) = (at, mark);
            InvalidateVisual();
        }

        public void Dispose()
        {
            _source?.ClearValue(OpacityProperty);
            _layer.Remove(this);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_mark is { } mark) dc.DrawRoundedRectangle(_accent, null, mark, 1.5, 1.5);
            var place = new Rect(_at.X - (Size / 2), _at.Y - (Size / 2), Size, Size);
            dc.PushOpacity(0.92);
            if (_icon is not null) dc.DrawImage(_icon, place);
            else dc.DrawRoundedRectangle(_accent, null, place, 10, 10);
            dc.Pop();
        }
    }
}
