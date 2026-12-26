using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.App.Controls;

/// <summary>Anel de progresso usado na nota de saúde e nos indicadores.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, (d, e) => ((RingGauge)d).Animate((double)e.NewValue)));
    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(RingGauge), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(RingGauge), new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    /// <summary>Desligado nos widgets: cada quadro da animação redesenharia a janela inteira.</summary>
    public bool IsAnimated { get; set; } = true;

    private void Animate(double value)
    {
        if (!IsAnimated || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(ShownProperty, null);
            SetValue(ShownProperty, value);
            return;
        }

        BeginAnimation(ShownProperty, new DoubleAnimation(value, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), center, radius, radius);
        var fraction = Math.Clamp((double)GetValue(ShownProperty), 0, 100) / 100;
        if (fraction <= 0) return;
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (fraction >= 0.9999)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        Point At(double f) => new(center.X + radius * Math.Sin(f * 2 * Math.PI), center.Y - radius * Math.Cos(f * 2 * Math.PI));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(0), false, false);
            g.ArcTo(At(fraction), new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }
}

/// <summary>Gráfico de linha compacto. Desenha direto na superfície, sem criar elementos por ponto.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<double>), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridProperty = DependencyProperty.Register(nameof(Grid), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(nameof(Capacity), typeof(int), typeof(Sparkline), new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Points { get => (IReadOnlyList<double>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Grid { get => (Brush?)GetValue(GridProperty); set => SetValue(GridProperty, value); }

    /// <summary>Quantidade de pontos que preenche a largura; com menos dados a linha cresce da direita para a esquerda.</summary>
    public int Capacity { get => (int)GetValue(CapacityProperty); set => SetValue(CapacityProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;
        if (Grid is not null)
        {
            var pen = new Pen(Grid, 1);
            foreach (var f in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
            {
                var y = Math.Round(f * (h - 1)) + 0.5;
                dc.DrawLine(pen, new Point(0, y), new Point(w, y));
            }
        }

        if (Points is not { Count: > 1 } points) return;
        var capacity = Capacity > 1 ? Capacity : points.Count;
        var step = w / (capacity - 1);
        var start = w - step * (points.Count - 1);
        Point At(int i) => new(start + i * step, 1.5 + (h - 3) * (1 - Math.Clamp(points[i], 0, 100) / 100));

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            l.BeginFigure(At(0), false, false);
            a.BeginFigure(new Point(start, h), true, true);
            a.LineTo(At(0), false, false);
            for (var i = 1; i < points.Count; i++)
            {
                l.LineTo(At(i), true, true);
                a.LineTo(At(i), false, false);
            }

            a.LineTo(new Point(w, h), false, false);
        }

        line.Freeze();
        area.Freeze();
        dc.PushOpacity(0.16);
        dc.DrawGeometry(Stroke, null, area);
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
    }
}

/// <summary>Mapa de armazenamento: a área de cada bloco é proporcional ao espaço ocupado.</summary>
public sealed class Treemap : FrameworkElement
{
    public static readonly DependencyProperty NodeProperty = DependencyProperty.Register(nameof(Node), typeof(FolderNode), typeof(Treemap), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(Treemap));

    // Uma única família de cor com intensidades distintas: a cor não carrega significado além de separar vizinhos.
    private static readonly Color[] Shades = [Color.FromRgb(0x1F, 0x6F, 0xD6), Color.FromRgb(0x1B, 0x5F, 0xB8), Color.FromRgb(0x25, 0x7C, 0xE8), Color.FromRgb(0x18, 0x52, 0x9F), Color.FromRgb(0x2B, 0x6A, 0xBE)];

    private readonly List<(Rect Area, FolderNode? Node, string Label, long Size)> _tiles = [];
    private int _hover = -1;

    public FolderNode? Node { get => (FolderNode?)GetValue(NodeProperty); set => SetValue(NodeProperty, value); }

    /// <summary>Recebe a pasta clicada.</summary>
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        _tiles.Clear();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // Recebe o mouse em toda a área.
        if (Node is null || Node.Size <= 0 || ActualWidth < 20 || ActualHeight < 20) return;

        var items = Node.Children.Where(c => c.Size > 0).Select(c => (Node: (FolderNode?)c, Label: c.Name, c.Size)).ToList();
        var rest = Node.Size - items.Sum(i => i.Size);
        if (rest > Node.Size / 200) items.Add((null, "Arquivos soltos e pastas pequenas", rest));
        items = [.. items.OrderByDescending(i => i.Size)];
        // Blocos menores que alguns pixels seriam ilegíveis e só custariam desenho.
        var minimum = Node.Size / Math.Max(1, ActualWidth * ActualHeight / 220);
        Layout([.. items.Where(i => i.Size >= minimum)], new Rect(RenderSize));

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        for (var i = 0; i < _tiles.Count; i++)
        {
            var (area, node, label, size) = _tiles[i];
            var inner = new Rect(area.X + 1, area.Y + 1, Math.Max(0, area.Width - 2), Math.Max(0, area.Height - 2));
            var color = node is null ? Color.FromRgb(0x4A, 0x54, 0x63) : Shades[i % Shades.Length];
            if (i == _hover) color = Color.FromRgb((byte)Math.Min(255, color.R + 28), (byte)Math.Min(255, color.G + 28), (byte)Math.Min(255, color.B + 28));
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, inner, 6, 6);
            if (inner.Width < 54 || inner.Height < 24) continue;
            var name = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 12.5, Brushes.White, dpi) { MaxTextWidth = inner.Width - 14, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(name, new Point(inner.X + 8, inner.Y + 5));
            if (inner.Height < 42) continue;
            var amount = new FormattedText(Format.Bytes(size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11.5, new SolidColorBrush(Color.FromArgb(0xD0, 255, 255, 255)), dpi) { MaxTextWidth = inner.Width - 14, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(amount, new Point(inner.X + 8, inner.Y + 22));
        }
    }

    /// <summary>Algoritmo "squarified": mantém os blocos próximos de quadrados, mais fáceis de comparar.</summary>
    private void Layout(List<(FolderNode? Node, string Label, long Size)> items, Rect area)
    {
        double total = items.Sum(i => (double)i.Size);
        var index = 0;
        while (index < items.Count && area.Width > 1 && area.Height > 1)
        {
            var side = Math.Min(area.Width, area.Height);
            var scale = area.Width * area.Height / total;
            double row = 0, worst = double.MaxValue;
            var end = index;
            while (end < items.Count)
            {
                var next = row + items[end].Size * scale;
                double Ratio(double tile) => Math.Max(side * side * tile / (next * next), next * next / (side * side * tile));
                var ratio = Math.Max(Ratio(items[index].Size * scale), Ratio(items[end].Size * scale));
                if (ratio > worst) break;
                (row, worst) = (next, ratio);
                end++;
            }

            var thickness = row / side;
            double offset = 0;
            for (var i = index; i < end; i++)
            {
                var length = items[i].Size * scale / thickness;
                var tile = area.Width >= area.Height
                    ? new Rect(area.X, area.Y + offset, Math.Min(thickness, area.Width), length)
                    : new Rect(area.X + offset, area.Y, length, Math.Min(thickness, area.Height));
                _tiles.Add((tile, items[i].Node, items[i].Label, items[i].Size));
                offset += length;
                total -= items[i].Size;
            }

            area = area.Width >= area.Height
                ? new Rect(area.X + thickness, area.Y, Math.Max(0, area.Width - thickness), area.Height)
                : new Rect(area.X, area.Y + thickness, area.Width, Math.Max(0, area.Height - thickness));
            index = end;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        var hover = _tiles.FindIndex(t => t.Area.Contains(position));
        if (hover == _hover) return;
        _hover = hover;
        Cursor = hover >= 0 && _tiles[hover].Node is { Children.Count: > 0 } ? Cursors.Hand : null;
        ToolTip = hover < 0 ? null : $"{_tiles[hover].Label}\n{Format.Bytes(_tiles[hover].Size)}" + (_tiles[hover].Node is { } n ? $" em {Format.Plural(n.FileCount, "arquivo", "arquivos")}" : "");
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_hover >= 0 && _hover < _tiles.Count && _tiles[_hover].Node is { Children.Count: > 0 } node && Command?.CanExecute(node) == true) Command.Execute(node);
    }
}
