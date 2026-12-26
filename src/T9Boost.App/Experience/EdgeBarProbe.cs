using System.Windows.Interop;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Experience;

/// <summary>Só do autoteste: reserva o topo da tela e espera ser encerrado à força, para conferir se o espaço volta sem o T9Boost.</summary>
internal static class EdgeBarProbe
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return 87;
        using var window = new HwndSource(new("T9Boost - teste da reserva") { Width = 200, Height = 28, WindowStyle = unchecked((int)0x90000000) });
        using var edge = new EdgeBar(window.Handle);
        var screen = Screens.BoundsOf(Screens.All().First(s => s.IsPrimary).Id);
        edge.Reserve(new(screen.Left, screen.Top, screen.Right, screen.Bottom), 60);
        Dispatcher.Run();
        return 0;
    }
}
