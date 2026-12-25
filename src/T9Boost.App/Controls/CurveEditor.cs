using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using T9Boost.Core.Fans;

namespace T9Boost.App.Controls;

/// <summary>
/// Curva de temperatura por velocidade. Arrastar move um ponto, duplo clique na área livre cria, Delete ou botão direito remove. Pelo teclado,
/// Page Up e Page Down escolhem o ponto e as setas o movem.
/// </summary>
public sealed class CurveEditor : FrameworkElement
{
    private const double LeftEdge = 40, BottomEdge = 22, TopEdge = 10, RightEdge = 14, Radius = 6;
    private static readonly Typeface Face = new("Segoe UI Variable Text, Segoe UI");
    private int _selected = -1;
    private bool _dragging;

    public static readonly DependencyProperty CurveProperty = DependencyProperty.Register(nameof(Curve), typeof(FanCurve), typeof(CurveEditor), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
    public static readonly DependencyProperty RoleProperty = DependencyProperty.Register(nameof(Role), typeof(FanRole), typeof(CurveEditor), new FrameworkPropertyMetadata(FanRole.Processor, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CelsiusProperty = DependencyProperty.Register(nameof(Celsius), typeof(double?), typeof(CurveEditor), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LimitProperty = DependencyProperty.Register(nameof(Limit), typeof(double?), typeof(CurveEditor), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = Paint(nameof(Stroke));
    public static readonly DependencyProperty GridProperty = Paint(nameof(Grid));
    public static readonly DependencyProperty TextProperty = Paint(nameof(Text));
    public static readonly DependencyProperty SurfaceProperty = Paint(nameof(Surface));
    public static readonly DependencyProperty DangerProperty = Paint(nameof(Danger));

    public CurveEditor() => (Focusable, FocusVisualStyle) = (true, null);

    public FanCurve? Curve { get => (FanCurve?)GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
    public FanRole Role { get => (FanRole)GetValue(RoleProperty); set => SetValue(RoleProperty, value); }

    /// <summary>Temperatura agora, marcada no gráfico.</summary>
    public double? Celsius { get => (double?)GetValue(CelsiusProperty); set => SetValue(CelsiusProperty, value); }
    public double? Limit { get => (double?)GetValue(LimitProperty); set => SetValue(LimitProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Grid { get => (Brush)GetValue(GridProperty); set => SetValue(GridProperty, value); }
    public Brush Text { get => (Brush)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Surface { get => (Brush)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    public Brush Danger { get => (Brush)GetValue(DangerProperty); set => SetValue(DangerProperty, value); }

    private static DependencyProperty Paint(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(CurveEditor), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private double X(double celsius) => LeftEdge + (celsius - FanCurve.MinimumCelsius) / (FanCurve.MaximumCelsius - FanCurve.MinimumCelsius) * (ActualWidth - LeftEdge - RightEdge);
    private double Y(double percent) => TopEdge + (1 - percent / 100) * (ActualHeight - TopEdge - BottomEdge);
    private double CelsiusAt(double x) => FanCurve.MinimumCelsius + (x - LeftEdge) / (ActualWidth - LeftEdge - RightEdge) * (FanCurve.MaximumCelsius - FanCurve.MinimumCelsius);
    private double PercentAt(double y) => 100 * (1 - (y - TopEdge) / (ActualHeight - TopEdge - BottomEdge));

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 120 || ActualHeight < 80) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Recebe cliques na área livre.
        var grid = new Pen(Grid, 1);
        for (var percent = 0; percent <= 100; percent += 25)
        {
            var y = Math.Round(Y(percent)) + 0.5;
            dc.DrawLine(grid, new(LeftEdge, y), new(ActualWidth - RightEdge, y));
            Label(dc, $"{percent}%", new(LeftEdge - 8, y), TextAlignment.Right, middle: true);
        }

        for (var celsius = 20; celsius <= 100; celsius += 10) Label(dc, $"{celsius}°", new(X(celsius), ActualHeight - BottomEdge + 5), TextAlignment.Center, middle: false);
        if (Limit is { } limit and >= FanCurve.MinimumCelsius and <= FanCurve.MaximumCelsius) dc.DrawLine(new Pen(Danger, 1.5) { DashStyle = DashStyles.Dash }, new(X(limit), TopEdge), new(X(limit), ActualHeight - BottomEdge));
        if (Curve is not { } curve) return;

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new(X(FanCurve.MinimumCelsius), Y(curve.Points[0].Percent)), false, false);
            foreach (var p in curve.Points) g.LineTo(new(X(p.Celsius), Y(p.Percent)), true, true);
            g.LineTo(new(X(FanCurve.MaximumCelsius), Y(curve.Points[^1].Percent)), true, true);
        }

        line.Freeze();
        dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round }, line);
        for (var i = 0; i < curve.Points.Count; i++)
        {
            var at = new Point(X(curve.Points[i].Celsius), Y(curve.Points[i].Percent));
            dc.DrawEllipse(i == _selected ? Stroke : Surface, new Pen(Stroke, 2), at, Radius, Radius);
        }

        if (Celsius is { } now)
        {
            var at = new Point(X(Math.Clamp(now, FanCurve.MinimumCelsius, FanCurve.MaximumCelsius)), Y(curve.At(now)));
            dc.DrawLine(new Pen(Text, 1) { DashStyle = DashStyles.Dot }, new(at.X, TopEdge), new(at.X, ActualHeight - BottomEdge));
            dc.DrawEllipse(Text, null, at, 4, 4);
            var left = at.X > ActualWidth - 150 || Limit is { } near && X(near) > at.X && X(near) - at.X < 120; // Sem cobrir a linha do limite.
            Label(dc, $"agora {now:0} °C, {curve.At(now):0}%", new(at.X + (left ? -10 : 10), ActualHeight - BottomEdge - 12), left ? TextAlignment.Right : TextAlignment.Left, middle: true);
        }

        if (_selected >= 0 && _selected < curve.Points.Count && IsKeyboardFocused)
        {
            var p = curve.Points[_selected];
            Label(dc, $"{p.Celsius:0} °C, {p.Percent:0}%", new(X(p.Celsius), Y(p.Percent) + (p.Percent > 80 ? 18 : -18)), TextAlignment.Center, middle: true);
        }
    }

    private void Label(DrawingContext dc, string text, Point at, TextAlignment alignment, bool middle)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 11, Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var x = alignment switch { TextAlignment.Right => at.X - formatted.Width, TextAlignment.Center => at.X - formatted.Width / 2, _ => at.X };
        dc.DrawText(formatted, new(x, middle ? at.Y - formatted.Height / 2 : at.Y));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var at = e.GetPosition(this);
        Select(Hit(at));
        if (_selected < 0 && e.ClickCount == 2 && Curve is { } curve)
        {
            Curve = curve.Add(CelsiusAt(at.X));
            Select(Hit(new(at.X, Y(Curve.At(CelsiusAt(at.X))))));
        }

        _dragging = _selected >= 0 && CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_dragging && Curve is { } curve) Curve = curve.Move(_selected, CelsiusAt(at.X), PercentAt(at.Y), Role);
        else Cursor = Hit(at) >= 0 ? Cursors.Hand : null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) => _dragging = false;

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        Select(Hit(e.GetPosition(this)));
        Delete();
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        if (_selected < 0) _selected = 0;
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => Select(-1);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Curve is not { } curve || _selected < 0 || _selected >= curve.Points.Count) return;
        var p = curve.Points[_selected];
        switch (e.Key)
        {
            case Key.PageUp: Select(Math.Min(_selected + 1, curve.Points.Count - 1)); break;
            case Key.PageDown: Select(Math.Max(_selected - 1, 0)); break;
            case Key.Left: Curve = curve.Move(_selected, p.Celsius - 1, p.Percent, Role); break;
            case Key.Right: Curve = curve.Move(_selected, p.Celsius + 1, p.Percent, Role); break;
            case Key.Up: Curve = curve.Move(_selected, p.Celsius, p.Percent + 1, Role); break;
            case Key.Down: Curve = curve.Move(_selected, p.Celsius, p.Percent - 1, Role); break;
            case Key.Delete: Delete(); break;
            default: return;
        }

        e.Handled = true;
    }

    private void Delete()
    {
        if (Curve is not { } curve || _selected < 0) return;
        Curve = curve.Remove(_selected);
        Select(Math.Min(_selected, Curve.Points.Count - 1));
    }

    private void Select(int index)
    {
        _selected = index;
        InvalidateVisual();
    }

    private int Hit(Point at)
    {
        if (Curve is not { } curve) return -1;
        var (best, nearest) = (-1, 14.0);
        for (var i = 0; i < curve.Points.Count; i++)
            if ((new Point(X(curve.Points[i].Celsius), Y(curve.Points[i].Percent)) - at).Length is var distance && distance < nearest) (best, nearest) = (i, distance);
        return best;
    }
}
