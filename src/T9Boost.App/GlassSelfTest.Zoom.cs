using System.Diagnostics;
using System.Windows;
using T9Boost.Core.Glass;
using T9Boost.App.Services;

namespace T9Boost.App;

/// <summary>O zoom da barra com o ponteiro de verdade: cresce sob ele, cabe inteiro na barra, volta ao sair e não gasta nada parado.</summary>
internal sealed partial class GlassSelfTest
{
    private async Task ZoomAsync()
    {
        foreach (var (name, dock) in new[]
        {
            ("barra-zoom", new DockSettings()), ("barra-zoom-maximo", new DockSettings { Zoom = DockSettings.ZoomRange.Maximum }),
            ("barra-zoom-inteira", new DockSettings().Preset(TaskbarMode.Glass, GlassLevel.Light)), ("barra-sem-zoom", new DockSettings { Zoom = 0 }),
        })
        {
            var reading = await _manager.ApplyAsync(_settings with { Dock = dock }, null, default).ConfigureAwait(false);
            ExpectActive(reading, name);
            Check(reading.Zoom == (dock.Zoom > 0 ? GlassPartStatus.Applied : GlassPartStatus.Off), $"{name}: situação real do zoom ({reading.Zoom})");
            await LeaveAsync().ConfigureAwait(false);
            await Task.Delay(1500).ConfigureAwait(false);
            WindowInterop.GetWindowRect(FindWindow("Shell_TrayWnd", null), out var bar);
            var rest = Button();
            var before = Column(rest, bar.Top, bar.Bottom);
            await HoverAsync(rest).ConfigureAwait(false);
            var grown = Button();
            var after = Column(rest, bar.Top, bar.Bottom);
            GetCursorPos(out var pointer);
            var changed = Enumerable.Range(0, before.Length).Where(i => Differs(before[i], after[i])).ToList();
            _measures[name + "_zoom"] = $"parado {rest.Width:0}x{rest.Height:0}, sob o ponteiro {grown.Width:0}x{grown.Height:0}; barra {bar.Top}-{bar.Bottom}, desenho mudou em {(changed.Count == 0 ? "nada" : $"{bar.Top + changed[0]}-{bar.Top + changed[^1]}")}; ponteiro {pointer.X},{pointer.Y} sobre {ProcessOf(WindowFromPoint(pointer))}, botão em {rest.Left:0},{rest.Top:0}";
            await PhotoAsync(name).ConfigureAwait(false);
            // Pela largura: a altura que o Windows informa é cortada na borda da barra.
            if (dock.Zoom > 0)
            {
                Check(grown.Width > rest.Width * 1.1, $"{name}: o ícone cresce sob o ponteiro ({rest.Width:0} para {grown.Width:0})");
                await ConsumptionAsync(name, rest).ConfigureAwait(false);
            }
            else
            {
                Check(Math.Abs(grown.Width - rest.Width) < 1, $"{name}: desligado, o ícone não cresce");
            }

            await LeaveAsync().ConfigureAwait(false);
            await Task.Delay(1500).ConfigureAwait(false);
            var back = Button();
            Check(Math.Abs(back.Width - rest.Width) < 1 && Math.Abs(back.Left - rest.Left) < 2, $"{name}: volta ao tamanho de antes ({rest.Width:0} e {back.Width:0})");
        }
    }

    /// <summary>O ponteiro percorre a barra como a mão faria, e depois fica fora dela.</summary>
    private async Task ConsumptionAsync(string name, Rect button)
    {
        var start = ExplorerTime();
        var clock = Stopwatch.StartNew();
        for (var i = 0; clock.Elapsed < TimeSpan.FromSeconds(4); i++)
        {
            Point((int)(button.Left + (i * 6 % 260)), (int)(button.Top + (button.Height / 2)));
            await Task.Delay(16).ConfigureAwait(false);
        }

        var moving = ExplorerTime();
        await LeaveAsync().ConfigureAwait(false);
        await Task.Delay(2000).ConfigureAwait(false);
        var left = ExplorerTime();
        await Task.Delay(5000).ConfigureAwait(false);
        var idle = Percent(ExplorerTime() - left, 5);
        _measures[name + "_explorador_cpu"] = $"passando o mouse {Percent(moving - start, 4)}%, parado {idle}%";
        Check(idle < 1, $"{name}: parado, o zoom não usa o processador ({idle}%)");

        static TimeSpan ExplorerTime() => Process.GetProcessesByName("explorer").Aggregate(TimeSpan.Zero, (sum, p) => sum + p.TotalProcessorTime);
        static double Percent(TimeSpan used, double seconds) => Math.Round(100 * used.TotalSeconds / (seconds * Environment.ProcessorCount), 2);
    }

    private static async Task HoverAsync(Rect button)
    {
        for (var i = -4; i <= 0; i++)
        {
            Point((int)(button.Left + (button.Width / 2) + i), (int)(button.Top + (button.Height / 2)));
            await Task.Delay(60).ConfigureAwait(false);
        }

        await Task.Delay(900).ConfigureAwait(false);
    }

    /// <summary>Leva o ponteiro e o mexe como um mouse: a barra só reage a movimento de verdade, e não a uma mudança de posição.</summary>
    private static void Point(int x, int y)
    {
        SetCursorPos(x - 1, y);
        mouse_event(0x0001, 1, 0, 0, 0);
    }

    /// <summary>Sai da barra para cima, passo a passo, como a mão faria. Um salto de uma ponta à outra não existe em um mouse.</summary>
    private static async Task LeaveAsync()
    {
        GetCursorPos(out var from);
        for (var i = 0; i < 25; i++)
        {
            mouse_event(0x0001, 0, -8, 0, 0);
            await Task.Delay(12).ConfigureAwait(false);
        }

        Point(Math.Max(5, from.X), 5);
        await Task.Delay(200).ConfigureAwait(false);
    }

    /// <summary>O primeiro programa da barra.</summary>
    private static Rect Button() => Elements().Where(e => e.Current.AutomationId.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase)).Select(e => e.Current.BoundingRectangle).OrderBy(r => r.Left).FirstOrDefault();

    /// <summary>As cores de uma coluna da tela, de cima a baixo da barra, no meio do botão.</summary>
    private static uint[] Column(Rect button, int top, int bottom)
    {
        var screen = GetDC(0);
        try
        {
            return [.. Enumerable.Range(top, bottom - top).Select(y => GetPixel(screen, (int)(button.Left + (button.Width / 2)), y))];
        }
        finally
        {
            _ = ReleaseDC(0, screen);
        }
    }

    private static bool Differs(uint a, uint b) => Enumerable.Range(0, 3).Any(i => Math.Abs((int)((a >> (8 * i)) & 255) - (int)((b >> (8 * i)) & 255)) > 24);

    private static string ProcessOf(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var id);
        using var process = Process.GetProcessById((int)id);
        return process.ProcessName;
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out ScreenPoint point);
}
