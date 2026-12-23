using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using T9Boost.App.ViewModels;

namespace T9Boost.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _main;

    public MainWindow(MainViewModel main)
    {
        InitializeComponent();
        DataContext = _main = main;
        main.PropertyChanged += OnMainChanged;
        Closed += (_, _) => main.PropertyChanged -= OnMainChanged;
        StateChanged += (_, _) => ApplyState();
        SizeChanged += (_, e) =>
        {
            const double narrow = 1200;
            if (e.PreviousSize.Width == 0 || e.PreviousSize.Width < narrow != e.NewSize.Width < narrow) main.AdaptSidebar(e.NewSize.Width < narrow);
        };
        SourceInitialized += (_, _) =>
        {
            // Cantos arredondados do Windows 11, mesmo com a barra de título própria.
            var round = 2;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        };
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Page) when SystemParameters.ClientAreaAnimation:
                // Transição curta, respeitando a preferência de reduzir animações do Windows.
                PageHost.RenderTransform = new TranslateTransform();
                PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
                PageHost.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                break;
            case nameof(MainViewModel.Dialog):
                // O restante da janela deixa de receber teclado enquanto há uma pergunta aberta.
                Body.IsEnabled = _main.Dialog is null;
                if (_main.Dialog is { } dialog) Dispatcher.BeginInvoke(() => (dialog.Danger && dialog.Cancel is not null ? CancelButton : ConfirmButton).Focus(), DispatcherPriority.Input);
                break;
        }
    }

    private void ApplyState()
    {
        // Maximizada, a janela sem moldura ultrapassa a tela pela espessura da borda.
        var maximized = WindowState == WindowState.Maximized;
        Root.Margin = maximized ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : new Thickness(0);
        MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
