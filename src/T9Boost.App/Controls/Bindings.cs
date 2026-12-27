using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace T9Boost.App.Controls;

/// <summary>
/// Visível quando o valor é verdadeiro, não nulo, não vazio ou diferente de zero.
/// Parâmetro "not" inverte; "=Texto" compara com um valor.
/// </summary>
public sealed class ShowConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var rule = parameter as string ?? "";
        var truth = rule.StartsWith('=') ? string.Equals(value?.ToString(), rule[1..], StringComparison.Ordinal) : value switch
        {
            null => false, bool b => b, string s => s.Length > 0, int i => i != 0, long l => l != 0, ICollection c => c.Count > 0, _ => true,
        };
        if (rule == "not") truth = !truth;
        return targetType == typeof(bool) || targetType == typeof(bool?) ? truth : truth ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Altura de uma imagem 16:9 pela largura que ela recebeu.</summary>
public sealed class Aspect : IValueConverter
{
    public static readonly Aspect Wide = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is double width ? width * 9 / 16 : 0.0;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Aplica uma cor do tema pelo nome da situação (Good, Warn, Bad, Accent), acompanhando a troca de tema.</summary>
public static class Tint
{
    public static readonly DependencyProperty ForegroundProperty = Register("Foreground", TextBlock.ForegroundProperty, "");
    public static readonly DependencyProperty BackgroundProperty = Register("Background", Border.BackgroundProperty, "Soft");
    public static readonly DependencyProperty FillProperty = Register("Fill", Border.BackgroundProperty, "");
    public static readonly DependencyProperty StrokeProperty = Register("Stroke", RingGauge.StrokeProperty, "");
    public static readonly DependencyProperty BarProperty = Register("Bar", Control.ForegroundProperty, "");

    public static readonly DependencyProperty MercuryProperty = Register("Mercury", Thermometer.FillProperty, "");

    public static string GetMercury(DependencyObject o) => (string)o.GetValue(MercuryProperty);
    public static void SetMercury(DependencyObject o, string value) => o.SetValue(MercuryProperty, value);
    public static string GetForeground(DependencyObject o) => (string)o.GetValue(ForegroundProperty);
    public static void SetForeground(DependencyObject o, string value) => o.SetValue(ForegroundProperty, value);
    public static string GetBackground(DependencyObject o) => (string)o.GetValue(BackgroundProperty);
    public static void SetBackground(DependencyObject o, string value) => o.SetValue(BackgroundProperty, value);
    public static string GetFill(DependencyObject o) => (string)o.GetValue(FillProperty);
    public static void SetFill(DependencyObject o, string value) => o.SetValue(FillProperty, value);
    public static string GetStroke(DependencyObject o) => (string)o.GetValue(StrokeProperty);
    public static void SetStroke(DependencyObject o, string value) => o.SetValue(StrokeProperty, value);
    public static string GetBar(DependencyObject o) => (string)o.GetValue(BarProperty);
    public static void SetBar(DependencyObject o, string value) => o.SetValue(BarProperty, value);

    private static DependencyProperty Register(string name, DependencyProperty target, string suffix) => DependencyProperty.RegisterAttached(name, typeof(string), typeof(Tint),
        new PropertyMetadata(null, (o, e) => ((FrameworkElement)o).SetResourceReference(target, (e.NewValue as string ?? "Accent") + suffix)));
}

/// <summary>Encaminha a ordenação da tabela à página, que ordena os dados sem reflexão. Necessário com centenas de milhares de linhas.</summary>
public static class GridSort
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(GridSort), new PropertyMetadata(null, (o, _) =>
    {
        var grid = (DataGrid)o;
        grid.Sorting -= OnSorting;
        grid.Sorting += OnSorting;
    }));

    public static ICommand? GetCommand(DependencyObject o) => (ICommand?)o.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject o, ICommand? value) => o.SetValue(CommandProperty, value);

    private static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        GetCommand((DataGrid)sender)?.Execute(e.Column.SortMemberPath);
        if (((DataGrid)sender).DataContext is not ViewModels.OldFilesViewModel page) return;
        foreach (var column in ((DataGrid)sender).Columns) column.SortDirection = null;
        e.Column.SortDirection = page.CurrentSort.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
    }
}

/// <summary>Barras verticais por núcleo, desenhadas em uma única superfície.</summary>
public sealed class ThreadBars : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(ThreadBars), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(ThreadBars), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ThreadBars), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Values is not { Count: > 0 } values || ActualWidth < values.Count) return;
        const double gap = 4;
        var width = Math.Clamp((ActualWidth - gap * (values.Count - 1)) / values.Count, 1, 28);
        for (var i = 0; i < values.Count; i++)
        {
            var x = i * (width + gap);
            var height = ActualHeight * Math.Clamp(values[i], 0, 100) / 100;
            var radius = Math.Min(4, width / 2);
            dc.DrawRoundedRectangle(Track, null, new Rect(x, 0, width, ActualHeight), radius, radius);
            if (height > 0.5) dc.DrawRoundedRectangle(Fill, null, new Rect(x, ActualHeight - height, width, height), Math.Min(radius, height / 2), Math.Min(radius, height / 2));
        }
    }
}
