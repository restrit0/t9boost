using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.Core.Glass;
using T9Boost.Windows.Glass;

namespace T9Boost.App;

/// <summary>
/// As janelas de pastas com o fundo da barra, medidas na tela: uma janela metade preta, metade branca fica atrás da pasta, e a cor vista
/// através dela mostra a opacidade e o desfoque de verdade.
/// </summary>
internal sealed partial class GlassSelfTest
{
    /// <summary>Posição em que o roteiro deixa a pasta, onde o preto vira branco e uma faixa sem arquivos dentro dela.</summary>
    private const int FolderLeft = 120, FolderTop = 80, FolderWidth = 1050, FolderHeight = 600, Split = 820, EmptyTop = 600;
    private Dispatcher? _interface;
    private FolderGlass? _folders;
    private GlassSettings _shown = new();

    private sealed record FolderView(double Black, double White, double BeforeSplit, double AfterSplit)
    {
        /// <summary>Quanto do que está atrás aparece: 0 é um fundo liso e 1, nenhum fundo.</summary>
        public double Through => (White - Black) / 255;

        /// <summary>Perto de 1 com a borda nítida e de 0 com ela desfocada.</summary>
        public double Edge => White - Black < 8 ? 0 : (AfterSplit - BeforeSplit) / (White - Black);
        public override string ToString() => $"sobre preto {Black:0}, sobre branco {White:0}, passa {Through:0.00}, borda {Edge:0.00}";
    }

    private async Task FoldersAsync()
    {
        var dock = new DockSettings();
        var glass = _settings with { Dock = dock with { Opacity = 45, Blur = 15 } };
        await ApplyWithFoldersAsync(glass, "pastas com vidro").ConfigureAwait(false);
        await PhotoAsync("barra-pastas-vidro").ConfigureAwait(false);
        var blurred = await ViewAsync("pastas_45_desfoque").ConfigureAwait(false);
        Check(blurred.Through is > 0.3 and < 0.75, $"pastas: opacidade 45% deixa ver o que está atrás ({blurred})");
        Check(blurred.Edge < 0.5, $"pastas: o desfoque suaviza o que está atrás ({blurred})");

        // O restante só troca o fundo, sem gravar módulos: é o que muda de um valor para outro.
        var sharp = await ShowAsync(glass with { Dock = dock with { Opacity = 45, Blur = 0 } }, "pastas_45_sem_desfoque").ConfigureAwait(false);
        Check(sharp.Through is > 0.45 and < 0.65, $"pastas: a opacidade medida é a pedida ({sharp})");
        Check(sharp.Edge > 0.8, $"pastas: sem desfoque, a borda atrás fica nítida ({sharp})");
        await MeasureAsync("pastas_sem_desfoque").ConfigureAwait(false);
        var solid = await ShowAsync(glass with { Dock = dock with { Opacity = 100, Blur = 0 } }, "pastas_100_sem_desfoque").ConfigureAwait(false);
        Check(solid.Through < 0.05 && Math.Abs(solid.Black - 0xE6) < 10, $"pastas: opacidade 100% cobre tudo com a cor da barra ({solid})");
        solid = await ShowAsync(glass with { Dock = dock with { Opacity = 100, Blur = 15 } }, "pastas_100_desfoque").ConfigureAwait(false);
        Check(solid.Through < 0.05, $"pastas: opacidade 100% com desfoque também cobre tudo ({solid})");
        var clear = await ShowAsync(glass with { Dock = dock with { Opacity = 0, Blur = 15 } }, "pastas_0_desfoque").ConfigureAwait(false);
        Check(clear.Through > blurred.Through && clear.Edge < 0.5, $"pastas: opacidade 0% com desfoque ({clear})");

        await FollowAsync(glass with { Parts = [GlassPart.Taskbar] }).ConfigureAwait(false); // Só o ensaio pinta.
        FolderWindows.Paint(new(0xE6, 0xE6, 0xE6, 0, true));
        for (var i = 0; i < 14; i++) await ViewAsync($"ensaio_pintada_{i:00}").ConfigureAwait(false);
        await CloseFoldersAsync().ConfigureAwait(false);
        await PhotoAsync("barra-ensaio").ConfigureAwait(false);
        for (var i = 0; i < 14; i++) await ViewAsync($"ensaio_original_do_modulo_{i:00}").ConfigureAwait(false);

        // Uma pasta aberta depois, sem nenhum aviso do T9Boost, já aparece com o fundo escolhido.
        await ApplyWithFoldersAsync(_settings with { Dock = dock.Preset(TaskbarMode.Transparent, GlassLevel.Light) }, "pastas transparentes").ConfigureAwait(false);
        await CloseFoldersAsync().ConfigureAwait(false);
        await PhotoAsync("barra-pastas-transparente").ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        clear = await ViewAsync("pastas_nova_transparente").ConfigureAwait(false);
        Check(clear.Through > 0.9 && clear.Edge > 0.8, $"pastas: uma janela nova já abre transparente ({clear})");
    }

    /// <summary>No tema escuro, o dock escuro dá às pastas o tom dele.</summary>
    private async Task DarkFoldersAsync()
    {
        await ApplyWithFoldersAsync(_settings with { Dock = new DockSettings().Preset(TaskbarMode.DarkDock, GlassLevel.Light) with { Opacity = 60 } }, "pastas no dock escuro").ConfigureAwait(false);
        await PhotoAsync("barra-pastas-escuro").ConfigureAwait(false);
        var dark = await ViewAsync("pastas_escuro_60").ConfigureAwait(false);
        Check(dark.Through is > 0.3 and < 0.5 && dark.Black < 20, $"pastas: tom do dock escuro ({dark})");
    }

    private async Task ApplyWithFoldersAsync(GlassSettings settings, string name)
    {
        ExpectActive(await _manager.ApplyAsync(settings, null, default).ConfigureAwait(false), name);
        await FollowAsync(settings).ConfigureAwait(false);
        _measures[name.Replace(' ', '_') + "_marcadas"] = FolderWindows.Marked().Count;
    }

    private async Task<FolderView> ShowAsync(GlassSettings settings, string name)
    {
        await FollowAsync(settings).ConfigureAwait(false);
        return await ViewAsync(name).ConfigureAwait(false);
    }

    /// <summary>A mesma classe que o aplicativo usa, em uma linha de interface como a dele.</summary>
    private async Task FollowAsync(GlassSettings settings)
    {
        if (_interface is null)
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var thread = new Thread(() =>
            {
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _interface = await ready.Task.ConfigureAwait(false);
        }

        await (await _interface.InvokeAsync(() =>
        {
            _shown = settings;
            _folders ??= new(() => FolderGlass.Wanted(_manager, _shown));
            return _folders.RefreshAsync();
        })).ConfigureAwait(false);
        await Task.Delay(3500).ConfigureAwait(false); // Até a última conferência da janela.
    }

    /// <summary>Mede a janela de pastas aberta, com o fundo de duas cores logo atrás dela.</summary>
    private async Task<FolderView> ViewAsync(string name)
    {
        var folder = FindWindow("CabinetWClass", null);
        const nint topmost = -1, normal = -2;
        var (back, behind) = await _interface!.InvokeAsync(() =>
        {
            var halves = new Grid();
            halves.ColumnDefinitions.Add(new() { Width = new(Split) });
            halves.ColumnDefinitions.Add(new());
            var white = new Border { Background = Brushes.White };
            Grid.SetColumn(white, 1);
            halves.Children.Add(new Border { Background = Brushes.Black });
            halves.Children.Add(white);
            var window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Left = 0, Top = 0, Width = 1440, Height = 740, Topmost = true, Content = halves };
            window.Show();
            return (window, new WindowInteropHelper(window).Handle);
        });
        // Outros programas da máquina, como o console do próprio GitHub, podem passar para a frente: a leitura só vale com a pasta à vista.
        FolderView? view = null;
        for (var i = 0; i < 10 && view is null; i++)
        {
            SetWindowPos(folder, topmost, FolderLeft, FolderTop, FolderWidth, FolderHeight, 0x0010);
            SetWindowPos(behind, folder, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            await Task.Delay(1500).ConfigureAwait(false);
            if (!IsInSight(folder)) continue;
            view = Look();
            if (!IsInSight(folder)) view = null;
        }

        if (view is { Through: < 0.1 } && name.StartsWith("ensaio", StringComparison.Ordinal))
        {
            List<string> steps = [Between(folder, behind)];
            await PhotoAsync("tela-" + name).ConfigureAwait(false);
            steps.Add("depois da foto: " + Look());
            await Task.Delay(8000).ConfigureAwait(false);
            steps.Add("8 s depois: " + Look());
            SetWindowPos(behind, 0, 0, 20, 0, 0, 0x0001 | 0x0004 | 0x0010);
            await Task.Delay(1000).ConfigureAwait(false);
            steps.Add("fundo movido: " + Look());
            SetWindowPos(folder, 0, FolderLeft + 1, FolderTop, FolderWidth, FolderHeight, 0x0014);
            await Task.Delay(1000).ConfigureAwait(false);
            steps.Add("pasta movida: " + Look());
            _measures[name + "_passos"] = steps;
        }

        SetWindowPos(folder, normal, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        await _interface.InvokeAsync(back.Close);
        _measures[name] = view?.ToString() ?? "a pasta ficou coberta";
        return view ?? throw new InvalidOperationException(name + ": outra janela cobriu a pasta em todas as tentativas.");

        static bool IsInSight(nint window)
        {
            const uint root = 2;
            return new[] { Split - 180, Split - 7, Split + 6, Split + 178 }.All(x => GetAncestor(WindowFromPoint(new() { X = x, Y = EmptyTop + 15 }), root) == window);
        }

        static string Between(nint top, nint bottom)
        {
            var found = new List<string>();
            for (var window = GetWindow(top, 2); window != 0 && found.Count < 12; window = GetWindow(window, 2))
            {
                if (window == bottom) return "entre: " + string.Join(", ", found);
                if (IsWindowVisible(window) == 0) continue;
                var type = new char[64];
                found.Add(new string(type, 0, GetClassName(window, type, type.Length)));
            }

            return "fundo não encontrado logo atrás: " + string.Join(", ", found);
        }

        static FolderView Look()
        {
            var screen = GetDC(0);
            try
            {
                return new(Average(screen, Split - 180, 60), Average(screen, Split + 120, 60), Average(screen, Split - 7, 4), Average(screen, Split + 3, 4));
            }
            finally
            {
                _ = ReleaseDC(0, screen);
            }
        }

        static double Average(nint screen, int left, int width)
        {
            var values = new List<int>();
            for (var x = left; x < left + width; x += 2)
                for (var y = EmptyTop; y < EmptyTop + 30; y += 5)
                {
                    var color = GetPixel(screen, x, y);
                    values.Add((int)((color & 255) + ((color >> 8) & 255) + ((color >> 16) & 255)) / 3);
                }

            values.Sort();
            return values[values.Count / 2]; // Uma linha ou letra no caminho não conta.
        }
    }

    private static async Task CloseFoldersAsync()
    {
        const uint close = 0x0010;
        for (var i = 0; i < 10 && FindWindow("CabinetWClass", null) is var window and not 0; i++)
        {
            PostMessage(window, close, 0, 0);
            await Task.Delay(700).ConfigureAwait(false);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(ScreenPoint point);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint relation);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(nint window, [Out] char[] name, int size);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint kind);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetPixel(nint context, int x, int y);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint first, nint second);
}
