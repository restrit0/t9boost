using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using T9Boost.App.Services;

namespace T9Boost.App;

/// <summary>
/// Janela dos autotestes, metade preta, metade branca, que fica atrás do que é medido. Nas máquinas de teste, o Windows às vezes não desenha uma
/// janela comum recém-aberta, embora responda que ela está lá. Esta é do mesmo tipo do painel, e nada é medido antes de as cores aparecerem na tela.
/// </summary>
internal sealed partial class ComparisonWindow : Window
{
    private const uint Invalid = 0xFFFFFFFF; // Fora da tela.

    private ComparisonWindow(double left, double top, double split, double width, double height)
    {
        var halves = new Grid();
        halves.ColumnDefinitions.Add(new() { Width = new(split) });
        halves.ColumnDefinitions.Add(new());
        var white = new Border { Background = Brushes.White };
        Grid.SetColumn(white, 1);
        halves.Children.Add(new Border { Background = Brushes.Black });
        halves.Children.Add(white);
        (WindowStyle, ResizeMode, AllowsTransparency, ShowInTaskbar, ShowActivated, Topmost) = (WindowStyle.None, ResizeMode.NoResize, true, false, false, true);
        (Left, Top, Width, Height, Content) = (left, top, width, height, halves);
    }

    public nint Handle { get; private set; }

    /// <summary>Coluna da tela em que o preto vira branco.</summary>
    public int SplitX { get; private set; }

    /// <summary>Na linha de interface. Abre de novo se as cores não aparecerem e anota cada vez que isso acontece.</summary>
    public static async Task<ComparisonWindow> OpenAsync(double left, double top, double split, double width, double height, Action<string> note)
    {
        for (var attempt = 1; ; attempt++)
        {
            var window = new ComparisonWindow(left, top, split, width, height);
            window.Show();
            window.Handle = new WindowInteropHelper(window).Handle;
            WindowInterop.GetWindowRect(window.Handle, out var area);
            window.SplitX = area.Left + (int)Math.Round(split * VisualTreeHelper.GetDpi(window).DpiScaleX);
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(100);
                if (window.IsDrawn(area.Top + 5)) return window;
            }

            note($"tentativa {attempt}: a janela de comparação não apareceu na tela");
            if (attempt == 5) return window; // Quem mede confere de novo e reprova.
            window.Close();
        }
    }

    /// <summary>De qualquer linha: nesta altura da tela, os dois lados da divisa têm a cor certa.</summary>
    public bool IsDrawn(int y) => Shows(SplitX - 20, y) && Shows(SplitX + 20, y);

    /// <summary>A sombra que o Windows faz embaixo de uma pasta leva o branco a até 136: vale um cinza claro neutro, que nada mais na tela tem.</summary>
    public bool Shows(int x, int y)
    {
        var screen = GetDC(0);
        var color = GetPixel(screen, x, y);
        _ = ReleaseDC(0, screen);
        if (color == Invalid) return false;
        uint red = color & 255, green = (color >> 8) & 255, blue = (color >> 16) & 255;
        uint darkest = Math.Min(red, Math.Min(green, blue)), lightest = Math.Max(red, Math.Max(green, blue));
        return x < SplitX ? lightest < 30 : darkest > 120 && lightest - darkest < 10;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetPixel(nint context, int x, int y);
}
