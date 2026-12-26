using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using T9Boost.App.Services;
using T9Boost.Core.Performance;

namespace T9Boost.App.Controls;

/// <summary>Termômetro cujo nível sobe com a situação térmica: a informação não depende só da cor.</summary>
public sealed class Thermometer : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(nameof(Level), typeof(ThermalLevel), typeof(Thermometer), new FrameworkPropertyMetadata(ThermalLevel.Unknown, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Thermometer), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public ThermalLevel Level { get => (ThermalLevel)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, bulb = w / 2 - 0.5;
        var center = new Point(w / 2, h - bulb - 0.5);
        var tube = new RectangleGeometry(new Rect(w / 2 - w * 0.25, 0.5, w * 0.5, h - bulb), w * 0.25, w * 0.25);
        var outline = new CombinedGeometry(GeometryCombineMode.Union, tube, new EllipseGeometry(center, bulb, bulb));
        outline.Freeze();
        dc.DrawGeometry(null, new Pen(Fill, 1), outline);
        dc.DrawEllipse(Fill, null, center, bulb - 1.4, bulb - 1.4);
        var part = Level switch { ThermalLevel.Normal => 0.3, ThermalLevel.Elevated => 0.55, ThermalLevel.NearLimit => 0.8, ThermalLevel.Critical => 1, _ => 0 };
        if (part <= 0) return;
        var height = (center.Y - 2) * part;
        dc.DrawRectangle(Fill, null, new Rect(w / 2 - 0.75, center.Y - height, 1.5, height));
    }
}

/// <summary>Campo que grava a combinação de teclas pressionada. A aparência está em Controls.xaml.</summary>
public sealed class HotkeyBox : Control
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(nameof(Hotkey), typeof(string), typeof(HotkeyBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, e) => o.SetValue(ShownProperty, e.NewValue is string { Length: > 0 } text ? text : None)));

    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(string), typeof(HotkeyBox), new(None));
    private const string None = "Nenhum";

    public string Hotkey { get => (string)GetValue(HotkeyProperty); set => SetValue(HotkeyProperty, value); }

    /// <summary>O que aparece no campo.</summary>
    public string Shown => (string)GetValue(ShownProperty);

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return;
        e.Handled = true;
        if (key is Key.Back or Key.Delete) Hotkey = "";
        else if (HotkeyText.Format(Keyboard.Modifiers, key) is { } text) Hotkey = text;
    }
}
