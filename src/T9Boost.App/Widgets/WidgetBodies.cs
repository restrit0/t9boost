using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Controls;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Performance;
using T9Boost.Core.Widgets;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Widgets;

/// <summary>Últimas leituras, compartilhadas por todos os widgets. Nulo é sempre "não informado", nunca zero.</summary>
internal sealed class WidgetFeed
{
    public DateTime Now { get; set; } = DateTime.Now;
    public PerformanceState? Performance { get; set; }

    /// <summary>A temperatura do processador ainda não foi ativada, e o T9Boost pode oferecer.</summary>
    public bool NeedsCpuSensor { get; set; }
    public Core.Fans.CoolingStatus? Cooling { get; set; }
    public (double Down, double Up)? Network { get; set; }
    public bool HasNetwork { get; set; }
    public IReadOnlyList<VolumeInfo> Volumes { get; set; } = [];
    public MediaReading? Media { get; set; }
    public WeatherCity? City { get; set; }
    public WeatherReport? Weather { get; set; }
    public bool WeatherFailed { get; set; }
}

/// <summary>O que um widget pode pedir ao T9Boost.</summary>
internal sealed record WidgetActions(Action OpenSettings, Action ActivateCpuSensor, Action<MediaCommand> SendMedia, Func<string> ReadNotes, Action<string> WriteNotes);

/// <summary>Conteúdo de um widget. Cada leitura muda só os textos e medidores que ficaram diferentes.</summary>
internal abstract class WidgetBody : ContentControl
{
    protected WidgetBody() => (Focusable, IsTabStop) = (false, false);

    public WidgetSettings Look { get; private set; } = new();
    protected WidgetActions Actions { get; private set; } = null!;
    protected Brush Ink { get; private set; } = Brushes.White;
    protected Brush Soft { get; private set; } = Brushes.White;
    protected Brush Faint { get; private set; } = Brushes.White;
    protected Brush Accent { get; private set; } = Brushes.White;

    public static WidgetBody Create(WidgetKind kind, WidgetSettings look, WidgetActions actions, ResourceDictionary theme)
    {
        WidgetBody body = kind switch
        {
            WidgetKind.Clock => new HeadlineBody(54, FontWeights.Light, f => f.Now.ToString("HH:mm", CultureInfo.InvariantCulture)),
            WidgetKind.Weekday => new HeadlineBody(62, FontWeights.SemiBold, f => f.Now.ToString("dddd", Format.Culture).ToUpper(Format.Culture), accented: true),
            WidgetKind.Date => new HeadlineBody(23, FontWeights.Normal, f => f.Now.ToString("d 'de' MMMM 'de' yyyy", Format.Culture)),
            WidgetKind.Calendar => new CalendarBody(),
            WidgetKind.Weather => new WeatherBody(),
            WidgetKind.Notes => new NotesBody(),
            WidgetKind.Cpu or WidgetKind.CpuTemperature or WidgetKind.Memory or WidgetKind.Gpu => new GaugeBody(kind),
            WidgetKind.Storage => new StorageBody(),
            WidgetKind.Network => new NetworkBody(),
            WidgetKind.Fans => new FansBody(),
            _ => new MediaBody(),
        };
        (body.Look, body.Actions) = (look, actions);
        var ink = look.Color.Length > 0 ? (Color)ColorConverter.ConvertFromString(look.Color) : ((SolidColorBrush)theme["Text"]).Color;
        body.Ink = Solid(ink, 1);
        body.Soft = Solid(ink, 0.72);
        body.Faint = Solid(ink, 0.2);
        body.Accent = Solid(look.Accent.Length > 0 ? (Color)ColorConverter.ConvertFromString(look.Accent) : ((SolidColorBrush)theme["Accent"]).Color, 1);
        var family = look.Font.Length > 0 ? $"{look.Font}, Segoe UI" : "Segoe UI Variable Display, Segoe UI";
        TextElement.SetFontFamily(body, new FontFamily(family));
        TextElement.SetForeground(body, body.Ink);
        body.Content = body.Build();
        return body;
    }

    public abstract void Update(WidgetFeed feed);

    /// <summary>Guarda o que estiver pendente antes de a janela fechar.</summary>
    public virtual void Leave()
    {
    }

    protected abstract UIElement Build();

    protected double Px(double size) => size * Look.TextSize / 100.0;

    protected TextBlock Text(double size, Brush? brush = null, FontWeight? weight = null) => new()
    {
        FontSize = Px(size), Foreground = brush ?? Ink, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    protected static T At<T>(T element, Thickness margin, HorizontalAlignment horizontal = HorizontalAlignment.Stretch) where T : FrameworkElement
    {
        (element.Margin, element.HorizontalAlignment) = (margin, horizontal);
        return element;
    }

    protected static StackPanel Stack(params UIElement[] children) => Fill(new StackPanel(), children);
    protected static StackPanel Row(params UIElement[] children) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, children);

    protected static T Fill<T>(T panel, params UIElement[] children) where T : Panel
    {
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    private static SolidColorBrush Solid(Color color, double opacity)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}

/// <summary>Hora, dia da semana e data: um texto grande.</summary>
internal sealed class HeadlineBody(double size, FontWeight weight, Func<WidgetFeed, string> read, bool accented = false) : WidgetBody
{
    private TextBlock _text = null!;

    protected override UIElement Build()
    {
        _text = At(Text(size, Look.Accent.Length > 0 && accented ? Accent : Ink, weight), default, HorizontalAlignment.Center);
        Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        (_text.LineHeight, _text.LineStackingStrategy) = (Px(size) * 1.16, LineStackingStrategy.BlockLineHeight);
        return _text;
    }

    public override void Update(WidgetFeed feed) => _text.Text = read(feed);
}

internal sealed class GaugeBody(WidgetKind kind) : WidgetBody
{
    private RingGauge _ring = null!;
    private TextBlock _value = null!, _detail = null!;

    protected override UIElement Build()
    {
        _ring = new RingGauge { Width = 84, Height = 84, Thickness = 7, Track = Faint, Stroke = Accent, IsAnimated = false };
        _value = At(Text(21, weight: FontWeights.SemiBold), default, HorizontalAlignment.Center);
        _value.VerticalAlignment = VerticalAlignment.Center;
        _detail = At(Text(11.5, Soft), default, HorizontalAlignment.Center);
        _detail.TextAlignment = TextAlignment.Center;
        var name = At(Text(12, weight: FontWeights.SemiBold), new(0, 8, 0, 1), HorizontalAlignment.Center);
        name.Text = kind switch { WidgetKind.Cpu => "CPU", WidgetKind.CpuTemperature => "Processador", WidgetKind.Memory => "RAM", _ => "GPU" };
        if (kind == WidgetKind.CpuTemperature) MouseLeftButtonUp += (_, _) => { if (_detail.Tag is true) Actions.ActivateCpuSensor(); };
        var panel = Stack(Fill(new Grid(), _ring, _value), name, _detail);
        panel.Width = Math.Max(92, Px(92));
        return panel;
    }

    public override void Update(WidgetFeed feed)
    {
        if (feed.Performance is not { } state)
        {
            Show(null, "", "");
            return;
        }

        var s = state.Sample;
        switch (kind)
        {
            case WidgetKind.Cpu:
                Show(s.CpuPercent, Percent(s.CpuPercent), s.CpuMhz is { } mhz ? $"{(mhz / 1000).ToString("0.0", Format.Culture)} GHz" : "");
                break;
            case WidgetKind.Memory:
                Show(s.Memory?.UsedPercent, Percent(s.Memory?.UsedPercent), s.Memory is { } m ? Format.Bytes(m.Used) : "");
                break;
            case WidgetKind.Gpu:
                Show(s.GpuPercent, Percent(s.GpuPercent), TemperatureReadout.Degrees(state.Gpu.Current));
                Colorize(_detail, state.Gpu.Level);
                break;
            default:
                var offer = state.Cpu.Current is null && feed.NeedsCpuSensor;
                Show(state.Cpu.Current, state.Cpu.Current is { } celsius ? $"{celsius:0}°" : "N/D", offer ? "Clique e ative" : state.Cpu.Maximum is { } high ? $"máx. {high:0}°" : "Sem leitura");
                _detail.Tag = offer;
                Colorize(_ring, state.Cpu.Level);
                break;
        }
    }

    private static string Percent(double? value) => value is { } v ? $"{v:0}%" : "N/D";

    private void Show(double? value, string text, string detail)
    {
        // Um ponto percentual não muda o desenho o bastante para justificar redesenhar a janela.
        var rounded = Math.Round(Math.Clamp(value ?? 0, 0, 100));
        if (_ring.Value != rounded) _ring.Value = rounded;
        (_value.Text, _detail.Text) = (text, detail);
    }

    /// <summary>Verde, amarelo, laranja e vermelho só com o limite do modelo conhecido; sem ele, a cor escolhida pelo usuário.</summary>
    private void Colorize(FrameworkElement target, ThermalLevel level)
    {
        if (Equals(target.Uid, level.ToString())) return;
        target.Uid = level.ToString();
        var known = level != ThermalLevel.Unknown;
        if (target is RingGauge)
        {
            if (known) target.SetResourceReference(RingGauge.StrokeProperty, TemperatureReadout.TintOf(level));
            else target.SetValue(RingGauge.StrokeProperty, Accent);
        }
        else if (known) target.SetResourceReference(TextBlock.ForegroundProperty, TemperatureReadout.TintOf(level));
        else target.SetValue(TextBlock.ForegroundProperty, Soft);
    }
}

internal sealed class CalendarBody : WidgetBody
{
    private readonly StackPanel _panel = new();
    private DateOnly _shown;

    protected override UIElement Build() => _panel;

    public override void Update(WidgetFeed feed)
    {
        var today = DateOnly.FromDateTime(feed.Now);
        if (today == _shown) return;
        _shown = today;
        _panel.Children.Clear();
        var title = feed.Now.ToString("MMMM 'de' yyyy", Format.Culture);
        var header = At(Text(15, weight: FontWeights.SemiBold), new(4, 0, 0, 8));
        header.Text = char.ToUpper(title[0], Format.Culture) + title[1..];
        var side = Px(32);
        var grid = new UniformGrid { Columns = 7, Width = side * 7 };
        foreach (var name in new[] { "D", "S", "T", "Q", "Q", "S", "S" }) grid.Children.Add(Cell(name, Soft, FontWeights.SemiBold, false));
        foreach (var day in MonthGrid.Build(today.Year, today.Month).SelectMany(w => w)) grid.Children.Add(Cell(day == 0 ? "" : day.ToString(CultureInfo.InvariantCulture), Ink, FontWeights.Normal, day == today.Day));
        Fill(_panel, header, grid);

        Border Cell(string text, Brush brush, FontWeight weight, bool isToday)
        {
            var label = At(Text(12.5, isToday ? Brushes.White : brush, isToday ? FontWeights.Bold : weight), default, HorizontalAlignment.Center);
            (label.Text, label.VerticalAlignment) = (text, VerticalAlignment.Center);
            return new Border { Height = Px(29), Child = new Border { Width = Px(27), Height = Px(27), CornerRadius = new(Px(13.5)), Background = isToday ? Accent : null, Child = label, HorizontalAlignment = HorizontalAlignment.Center } };
        }
    }
}

internal sealed class WeatherBody : WidgetBody
{
    // Já ocupa o lugar da previsão completa: crescer ao escolher a cidade cobriria os widgets vizinhos.
    private readonly StackPanel _panel = new() { MinWidth = 260, MinHeight = 164 };
    private (WeatherCity?, WeatherReport?, bool) _shown = (new("?", "", 0, 0), null, false);

    protected override UIElement Build()
    {
        MouseLeftButtonUp += (_, _) => { if (_shown.Item1 is null) Actions.OpenSettings(); };
        return _panel;
    }

    public override void Update(WidgetFeed feed)
    {
        var next = (feed.City, feed.Weather, feed.WeatherFailed);
        if (next == _shown) return;
        _shown = next;
        _panel.Children.Clear();
        if (feed.City is not { } city)
        {
            Fill(_panel, Line("Previsão do tempo", 14, Ink, FontWeights.SemiBold), Line("Clique para escolher a sua cidade.", 12, Soft));
            return;
        }

        var name = Line(city.Name, 13, Ink, FontWeights.SemiBold);
        name.MaxWidth = 232;
        if (feed.Weather is not { } w)
        {
            Fill(_panel, name, Line(feed.WeatherFailed ? "Sem conexão com a previsão." : "Buscando a previsão...", 12, Soft));
            return;
        }

        var (sky, text) = OpenMeteo.Describe(w.Code);
        var degrees = Line($"{w.Temperature:0}°", 40, Ink, FontWeights.Light);
        degrees.VerticalAlignment = VerticalAlignment.Center;
        var about = Stack(Line(text, 12.5, Ink), Line(string.Join("  ·  ", new[] { w.FeelsLike is { } feels ? $"sensação {feels:0}°" : null, w.Humidity is { } humidity ? $"umidade {humidity}%" : null }.Where(t => t is not null)), 11, Soft));
        about.VerticalAlignment = VerticalAlignment.Center;
        var now = Row(new WeatherIcon { Width = 44, Height = 44, Sky = sky, IsDay = w.IsDay, Ink = Ink, Accent = Accent, Margin = new(0, 0, 8, 0) }, degrees, At(about, new(10, 0, 0, 0)));
        now.Margin = new(0, 2, 0, 6);
        var days = new UniformGrid { Rows = 1 };
        foreach (var day in w.Days.Where(d => d.Date > DateOnly.FromDateTime(feed.Now)).Take(3))
        {
            var icon = new WeatherIcon { Width = 22, Height = 22, Sky = OpenMeteo.Describe(day.Code).Sky, IsDay = true, Ink = Ink, Accent = Accent, Margin = new(0, 2, 0, 2) };
            days.Children.Add(Stack(Center(Line(day.Date.ToString("ddd", Format.Culture).TrimEnd('.'), 11, Soft)), icon, Center(Line($"{day.Maximum:0}° {day.Minimum:0}°", 11, Ink)), Center(Line(day.RainChance is { } rain ? $"chuva {rain}%" : "", 10, Soft))));
        }

        Fill(_panel, name, now, days, At(Line($"{OpenMeteo.Credit}  ·  {w.TakenUtc.ToLocalTime():HH:mm}", 9.5, Soft), new(0, 6, 0, 0)));
    }

    private TextBlock Line(string text, double size, Brush brush, FontWeight? weight = null)
    {
        var block = Text(size, brush, weight);
        block.Text = text;
        return block;
    }

    private static TextBlock Center(TextBlock block) => At(block, default, HorizontalAlignment.Center);
}

/// <summary>Condição do tempo em traços simples, nas cores do widget.</summary>
public sealed class WeatherIcon : FrameworkElement
{
    public static readonly DependencyProperty SkyProperty = Register<WeatherSky>(nameof(Sky), default), IsDayProperty = Register(nameof(IsDay), true),
        InkProperty = Register<Brush>(nameof(Ink), Brushes.White), AccentProperty = Register<Brush>(nameof(Accent), Brushes.White);

    private static readonly Geometry Cloud = Frozen("M7,18 a4.2,4.2 0 0 1 -0.3,-8.4 a5.6,5.6 0 0 1 10.8,-1.4 a4.9,4.9 0 0 1 0.6,9.8 z");
    private static readonly Geometry Moon = Frozen("M15.5,14.8 a7,7 0 1 1 -6.3,-10.6 a5.8,5.8 0 0 0 6.3,10.6 z");
    private static readonly Geometry Bolt = Frozen("M12.6,15.5 l-2.4,4 h2 l-1,3.4 l3.6,-4.6 h-2 l1.4,-2.8 z");

    public WeatherSky Sky { get => (WeatherSky)GetValue(SkyProperty); set => SetValue(SkyProperty, value); }
    public bool IsDay { get => (bool)GetValue(IsDayProperty); set => SetValue(IsDayProperty, value); }
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(WeatherIcon), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        var scale = Math.Min(ActualWidth, ActualHeight) / 24;
        if (scale <= 0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - (24 * scale)) / 2, 0));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var line = new Pen(Accent, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (Sky == WeatherSky.Clear) Light(12, 12, 4.6);
        if (Sky == WeatherSky.PartlyCloudy) Light(16.5, 7.5, 3.4);
        if (Sky != WeatherSky.Clear)
        {
            if (Sky is not (WeatherSky.Cloudy or WeatherSky.PartlyCloudy)) dc.PushTransform(new TranslateTransform(0, -3));
            dc.DrawGeometry(Ink, null, Cloud);
            if (Sky is not (WeatherSky.Cloudy or WeatherSky.PartlyCloudy)) dc.Pop();
        }

        switch (Sky)
        {
            case WeatherSky.Rain:
                foreach (var x in new[] { 8.0, 12, 16 }) dc.DrawLine(line, new(x, 17.5), new(x - 1.2, 21));
                break;
            case WeatherSky.Snow:
                foreach (var x in new[] { 8.0, 12, 16 }) dc.DrawEllipse(Accent, null, new(x, x == 12 ? 20.5 : 18.5), 1.1, 1.1);
                break;
            case WeatherSky.Fog:
                foreach (var y in new[] { 18.0, 21 }) dc.DrawLine(line, new(6, y), new(18, y));
                break;
            case WeatherSky.Storm:
                dc.DrawGeometry(Accent, null, Bolt);
                break;
        }

        dc.Pop();
        dc.Pop();

        void Light(double x, double y, double radius)
        {
            if (!IsDay)
            {
                dc.PushTransform(new TranslateTransform(x - 11, y - 11));
                dc.DrawGeometry(Accent, null, Moon);
                dc.Pop();
                return;
            }

            dc.DrawEllipse(Accent, null, new(x, y), radius, radius);
            for (var i = 0; i < 8; i++)
            {
                var (sin, cos) = Math.SinCos(i * Math.PI / 4);
                dc.DrawLine(line, new(x + (cos * (radius + 2.2)), y + (sin * (radius + 2.2))), new(x + (cos * (radius + 4)), y + (sin * (radius + 4))));
            }
        }
    }

    private static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}

internal sealed class NotesBody : WidgetBody
{
    private readonly System.Windows.Threading.DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private TextBox _box = null!;

    protected override UIElement Build()
    {
        var title = At(Text(12, Soft, FontWeights.SemiBold), new(0, 0, 0, 6));
        title.Text = "Anotações";
        _box = new TextBox
        {
            Text = Actions.ReadNotes(), MaxLength = NotesStore.MaximumLength, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = Px(13.5), Foreground = Ink, CaretBrush = Ink, SelectionBrush = Accent,
            Background = Brushes.Transparent, BorderThickness = default, Padding = default, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, Template = Bare(),
        };
        System.Windows.Automation.AutomationProperties.SetName(_box, "Anotações");
        var hint = Text(13.5, Soft);
        (hint.Text, hint.IsHitTestVisible, hint.Margin) = (DesktopSettings.NotesPlaceholder, false, new(3, 0, 0, 0));
        ShowHint();
        _box.TextChanged += (_, _) =>
        {
            ShowHint();
            _save.Stop();
            _save.Start();
        };
        _box.GotKeyboardFocus += (_, _) => ShowHint();
        _box.LostKeyboardFocus += (_, _) =>
        {
            Leave();
            ShowHint();
        };
        _save.Tick += (_, _) => Leave();
        var panel = new DockPanel { Width = Look.Width, Height = Look.Height };
        DockPanel.SetDock(title, Dock.Top);
        return Fill(panel, title, Fill(new Grid(), hint, _box));

        void ShowHint() => hint.Visibility = _box.Text.Length == 0 && !_box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;

        static ControlTemplate Bare() => new(typeof(TextBox)) { VisualTree = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost") };
    }

    internal TextBox Box => _box;

    public override void Update(WidgetFeed feed)
    {
    }

    public override void Leave()
    {
        if (!_save.IsEnabled) return;
        _save.Stop();
        Actions.WriteNotes(_box.Text);
    }
}

/// <summary>Título, valor à direita e barra opcional. Usado pelos discos e pelas ventoinhas.</summary>
internal abstract class RowsBody : WidgetBody
{
    private readonly StackPanel _rows = new() { Width = 232 };
    private readonly List<(TextBlock Name, TextBlock Value, Border Bar, Border Track)> _lines = [];

    protected override UIElement Build() => _rows;

    protected void Show(IReadOnlyList<(string Name, string Value, double? Percent)> lines)
    {
        while (_lines.Count > lines.Count)
        {
            _lines.RemoveAt(_lines.Count - 1);
            _rows.Children.RemoveAt(_rows.Children.Count - 1);
        }

        while (_lines.Count < lines.Count)
        {
            var (name, value) = (Text(12.5, weight: FontWeights.SemiBold), Text(11.5, Soft));
            (name.VerticalAlignment, value.VerticalAlignment) = (VerticalAlignment.Center, VerticalAlignment.Center);
            DockPanel.SetDock(value, Dock.Right);
            var bar = new Border { Height = 5, CornerRadius = new(2.5), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border { Height = 5, CornerRadius = new(2.5), Background = Faint, Child = bar, Margin = new(0, 5, 0, 0) };
            _rows.Children.Add(At(Stack(Fill(new DockPanel(), value, name), track), new(0, _lines.Count == 0 ? 0 : 9, 0, 0)));
            _lines.Add((name, value, bar, track));
        }

        foreach (var ((name, value, percent), line) in lines.Zip(_lines))
        {
            (line.Name.Text, line.Value.Text) = (name, value);
            line.Track.Visibility = percent is null ? Visibility.Collapsed : Visibility.Visible;
            line.Bar.Width = Math.Round(_rows.Width * Math.Clamp(percent ?? 0, 0, 100) / 100);
        }
    }
}

internal sealed class StorageBody : RowsBody
{
    public override void Update(WidgetFeed feed) =>
        Show(feed.Volumes.Count == 0 ? [("Armazenamento", "Sem leitura", null)] : [.. feed.Volumes.Take(4).Select(v => ($"Disco {v.Root.TrimEnd('\\')}", $"{Format.Bytes(v.Free)} livres de {Format.Bytes(v.Total)}", (double?)(100 - v.FreePercent)))]);
}

internal sealed class FansBody : RowsBody
{
    protected override UIElement Build()
    {
        MouseLeftButtonUp += (_, _) => { if (Tag is true) Actions.ActivateCpuSensor(); };
        return base.Build();
    }

    public override void Update(WidgetFeed feed)
    {
        var sample = feed.Performance?.Sample;
        var lines = new List<(string, string, double?)>();
        // Com o Fan Boost ativo vale a leitura dele, que traz também a porcentagem aplicada.
        if (feed.Cooling is { Fans.Count: > 0 } cooling) lines.AddRange(cooling.Fans.Where(f => f.Rpm > 0).Take(5).Select(f => (f.Name, Rpm(f.Rpm!.Value), f.Percent)));
        else if (sample is not null) lines.AddRange(sample.Fans.Where(f => f.Rpm > 0).Take(5).Select(f => (f.Name, Rpm(f.Rpm), (double?)null)));
        if (sample?.GpuFanRpm is { } gpu) lines.Add(("Placa de vídeo", gpu > 0 ? Rpm(gpu) : "Parada", null));
        Tag = lines.Count == 0 && feed.NeedsCpuSensor;
        if (lines.Count == 0) lines.Add(("Ventoinhas", feed.NeedsCpuSensor ? "Clique e ative a leitura" : "Sem leitura", null));
        Show(lines);
    }

    private static string Rpm(double value) => $"{value.ToString("N0", Format.Culture)} RPM";
}

internal sealed class NetworkBody : WidgetBody
{
    private TextBlock _down = null!, _up = null!;

    protected override UIElement Build()
    {
        (_down, _up) = (Text(19, weight: FontWeights.SemiBold), Text(19, weight: FontWeights.SemiBold));
        var grid = new UniformGrid { Rows = 1, Width = 232 };
        foreach (var (label, value) in new[] { ("↓ Recebendo", _down), ("↑ Enviando", _up) })
        {
            var name = Text(11.5, Soft);
            name.Text = label;
            grid.Children.Add(Stack(name, At(value, new(0, 2, 0, 0))));
        }

        return grid;
    }

    public override void Update(WidgetFeed feed) => (_down.Text, _up.Text) = feed.Network is { } n ? (Speed(n.Down), Speed(n.Up)) : feed.HasNetwork ? ("...", "...") : ("Sem rede", "—");

    /// <summary>Em bits, como os planos de internet são vendidos.</summary>
    internal static string Speed(double bytesPerSecond)
    {
        var bits = bytesPerSecond * 8;
        return bits >= 1e9 ? $"{(bits / 1e9).ToString("0.00", Format.Culture)} Gb/s" : bits >= 1e6 ? $"{(bits / 1e6).ToString(bits >= 1e8 ? "0" : "0.0", Format.Culture)} Mb/s" : $"{(bits / 1e3).ToString("0", Format.Culture)} kb/s";
    }
}

internal sealed class MediaBody : WidgetBody
{
    private readonly Border _cover = new() { Width = 56, Height = 56, CornerRadius = new(8), Margin = new(0, 0, 12, 0) };
    private TextBlock _title = null!, _artist = null!, _note = null!;
    private StackPanel _buttons = null!;
    private Button _toggle = null!, _next = null!, _previous = null!;
    private byte[]? _shown;

    protected override UIElement Build()
    {
        (_title, _artist) = (Text(13.5, weight: FontWeights.SemiBold), Text(12, Soft));
        _note = new TextBlock { Text = "\uE8D6", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 22, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        (_cover.Background, _cover.Child) = (Faint, _note);
        (_previous, _toggle, _next) = (Control("\uE892", "Anterior", MediaCommand.Previous), Control("\uE768", "Reproduzir ou pausar", MediaCommand.Toggle), Control("\uE893", "Próxima", MediaCommand.Next));
        _buttons = At(Row(_previous, _toggle, _next), new(-6, 3, 0, 0));
        var text = Stack(_title, _artist, _buttons);
        text.VerticalAlignment = VerticalAlignment.Center;
        var panel = new DockPanel { Width = 232 };
        return Fill(panel, _cover, text);
    }

    public override void Update(WidgetFeed feed)
    {
        var media = feed.Media;
        _title.Text = media is null ? "Nada em reprodução" : media.Title.Length > 0 ? media.Title : "Sem título";
        _artist.Text = media?.Artist ?? "";
        _artist.Visibility = _artist.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _buttons.Visibility = media is null ? Visibility.Collapsed : Visibility.Visible;
        if (media is not null)
        {
            (_toggle.IsEnabled, _next.IsEnabled, _previous.IsEnabled) = (media.CanToggle, media.CanNext, media.CanPrevious);
            _toggle.Content = media.IsPlaying ? "\uE769" : "\uE768";
        }

        if (ReferenceEquals(media?.Cover, _shown)) return;
        _shown = media?.Cover;
        var picture = _shown is null ? null : Decode(_shown);
        _cover.Background = picture is null ? Faint : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        _note.Visibility = picture is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button Control(string glyph, string name, MediaCommand command)
    {
        var button = new Button { Content = glyph, Width = 28, Height = 24, Padding = default, Focusable = false, FontSize = 12, Foreground = Ink, ToolTip = name };
        button.SetResourceReference(StyleProperty, "IconButton");
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Actions.SendMedia(command);
        return button;
    }

    private static BitmapImage? Decode(byte[] bytes)
    {
        try
        {
            var picture = new BitmapImage();
            using var stream = new MemoryStream(bytes);
            picture.BeginInit();
            (picture.CacheOption, picture.DecodePixelWidth, picture.StreamSource) = (BitmapCacheOption.OnLoad, 128, stream);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            return null; // Formato que o Windows não abre: fica o ícone.
        }
    }
}
