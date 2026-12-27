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
        var blurred = await SeeThroughAsync("pastas_45_desfoque").ConfigureAwait(false);
        Check(blurred.Through is > 0.3 and < 0.75, $"pastas: opacidade 45% deixa ver o que está atrás ({blurred})");
        Check(blurred.Edge < 0.5, $"pastas: o desfoque suaviza o que está atrás ({blurred})");

        // O restante só troca o fundo, sem gravar módulos: é o que muda de um valor para outro.
        await FollowAsync(glass with { Dock = dock with { Opacity = 45, Blur = 0 } }).ConfigureAwait(false);
        var sharp = await SeeThroughAsync("pastas_45_sem_desfoque").ConfigureAwait(false);
        Check(sharp.Through is > 0.45 and < 0.65, $"pastas: a opacidade medida é a pedida ({sharp})");
        Check(sharp.Edge > 0.8, $"pastas: sem desfoque, a borda atrás fica nítida ({sharp})");
        await MeasureAsync("pastas_sem_desfoque").ConfigureAwait(false);
        var solid = await ShowAsync(glass with { Dock = dock with { Opacity = 100, Blur = 0 } }, "pastas_100_sem_desfoque").ConfigureAwait(false);
        Check(solid.Through < 0.05 && Math.Abs(solid.Black - 0xE6) < 10, $"pastas: opacidade 100% cobre tudo com a cor da barra ({solid})");
        solid = await ShowAsync(glass with { Dock = dock with { Opacity = 100, Blur = 15 } }, "pastas_100_desfoque").ConfigureAwait(false);
        Check(solid.Through < 0.05, $"pastas: opacidade 100% com desfoque também cobre tudo ({solid})");
        await FollowAsync(glass with { Dock = dock with { Opacity = 0, Blur = 15 } }).ConfigureAwait(false);
        var clear = await SeeThroughAsync("pastas_0_desfoque").ConfigureAwait(false);
        Check(clear.Through > blurred.Through && clear.Edge < 0.5, $"pastas: opacidade 0% com desfoque ({clear})");

        // Uma pasta aberta depois, sem nenhum aviso do T9Boost, já aparece com o fundo escolhido.
        await ApplyWithFoldersAsync(_settings with { Dock = dock.Preset(TaskbarMode.Transparent, GlassLevel.Light) }, "pastas transparentes").ConfigureAwait(false);
        await CloseFoldersAsync().ConfigureAwait(false);
        await PhotoAsync("barra-pastas-transparente").ConfigureAwait(false);
        await Task.Delay(1500).ConfigureAwait(false);
        clear = await SeeThroughAsync("pastas_nova_transparente").ConfigureAwait(false);
        Check(clear.Through > 0.9 && clear.Edge > 0.8, $"pastas: uma janela nova já abre transparente ({clear})");
    }

    /// <summary>No tema escuro, o dock escuro dá às pastas o tom dele.</summary>
    private async Task DarkFoldersAsync()
    {
        await ApplyWithFoldersAsync(_settings with { Dock = new DockSettings().Preset(TaskbarMode.DarkDock, GlassLevel.Light) with { Opacity = 60 } }, "pastas no dock escuro").ConfigureAwait(false);
        await PhotoAsync("barra-pastas-escuro").ConfigureAwait(false);
        var dark = await SeeThroughAsync("pastas_escuro_60").ConfigureAwait(false);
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
        await (await (await InterfaceAsync().ConfigureAwait(false)).InvokeAsync(() =>
        {
            _shown = settings;
            _folders ??= new(() => FolderGlass.Wanted(_manager, _shown));
            return _folders.RefreshAsync();
        })).ConfigureAwait(false);
        await Task.Delay(3500).ConfigureAwait(false); // Até a última conferência da janela.
    }

    private async Task<Dispatcher> InterfaceAsync()
    {
        if (_interface is not null) return _interface;
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return _interface = await ready.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Mede quando a pasta deve deixar ver o que está atrás. O Windows às vezes não percebe, dentro da pasta, uma janela que acabou de surgir
    /// atrás, e mostra a que estava lá antes: aconteceu 2 vezes em 14 com o fundo do T9Boost e 2 em 14 só com o do módulo. Por isso, um
    /// fundo quase liso é medido de novo com outra janela atrás, até quatro vezes: nenhum ajuste medido aqui deixa passar menos de 0,4. Todas as leituras ficam no relatório.
    /// </summary>
    private async Task<FolderView> SeeThroughAsync(string name)
    {
        var view = await ViewAsync(name).ConfigureAwait(false);
        for (var i = 2; i <= 4 && view.Through < 0.2; i++) view = await ViewAsync($"{name}_tentativa_{i}").ConfigureAwait(false);
        return view;
    }

    /// <summary>Mede a janela de pastas aberta, com o fundo de duas cores logo atrás dela.</summary>
    private async Task<FolderView> ViewAsync(string name)
    {
        var folder = VisibleFolder();
        const nint topmost = -1, normal = -2;
        var back = await (await _interface!.InvokeAsync(() => OpenComparisonAsync(name))).ConfigureAwait(false);
        var behind = back.Handle;
        // Outros programas da máquina, como o console do próprio GitHub, podem passar para a frente: a leitura só vale com a pasta à vista.
        FolderView? view = null;
        for (var i = 0; i < 24 && view is null; i++)
        {
            if (i is 4 or 12)
            {
                // Registra o que está no caminho; o roteiro fecha as telas de boas-vindas do Windows, traz a pasta para a frente e fotografa.
                _measures[$"{name}_coberta_{i}"] = Obstacle(folder);
                await PhotoAsync($"barra-coberta-{name}-{i}").ConfigureAwait(false);
                folder = VisibleFolder();
            }

            SetWindowPos(folder, topmost, FolderLeft, FolderTop, FolderWidth, FolderHeight, 0x0010);
            SetWindowPos(behind, folder, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            await Task.Delay(1500).ConfigureAwait(false);
            if (!InSight()) continue;
            view = Look();
            if (!InSight()) view = null;
        }

        SetWindowPos(folder, normal, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        await _interface.InvokeAsync(back.Close);
        _measures[name] = view?.ToString() ?? "a pasta ficou coberta";
        return view ?? throw new InvalidOperationException(name + ": outra janela cobriu a pasta em todas as tentativas.");

        // Acima e abaixo da pasta aparece a própria imagem de comparação.
        bool InSight() => IsInSight(folder) && HasReference(back, name, FolderTop - 30, Split - 180, Split + 178) && HasReference(back, name, FolderTop + FolderHeight + 10, Split - 180, Split + 178);

        static string Obstacle(nint window)
        {
            var above = GetAncestor(WindowFromPoint(new() { X = Split - 180, Y = EmptyTop + 15 }), 2);
            var folders = new List<string>();
            for (nint w = 0; folders.Count < 10 && (w = FindWindowEx(0, w, "CabinetWClass", null)) != 0;) folders.Add(DescribeWindow(w));
            return $"pasta {DescribeWindow(window)}; no ponto {DescribeWindow(above)}; todas: {string.Join(" | ", folders)}";
        }
    }

    private static string DescribeWindow(nint window)
    {
        var type = new char[64];
        var length = GetClassName(window, type, type.Length);
        _ = GetWindowThreadProcessId(window, out var id);
        WindowInterop.GetWindowRect(window, out var r);
        string process;
        try
        {
            using var owner = System.Diagnostics.Process.GetProcessById((int)id);
            process = owner.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            process = "?";
        }

        return $"{window:X} {new string(type, 0, length)} de {process}, visível {IsWindowVisible(window)}, sem resposta {IsHungAppWindow(window)}, {r.Left},{r.Top},{r.Right},{r.Bottom}";
    }

    /// <summary>
    /// A imagem de comparação precisa estar desenhada na tela e logo atrás do que é medido. Outra janela da máquina, como o console do GitHub, pode entrar no meio
    /// sem cobrir nada na frente: ela vai para o fundo, fica anotada e a leitura é refeita.
    /// </summary>
    private bool HasReference(ComparisonWindow reference, string name, int y, params int[] columns)
    {
        const int bottom = 1;
        var clear = true;
        foreach (var x in columns)
        {
            var found = GetAncestor(WindowFromPoint(new() { X = x, Y = y }), 2);
            if (found == reference.Handle)
            {
                // Estar lá não basta: as cores precisam estar mesmo na tela.
                if (reference.Shows(x, y)) continue;
                clear = false;
                _measures[name + "_no_meio"] = $"a janela de comparação não está desenhada em {x},{y}";
                continue;
            }

            clear = false;
            var intruder = DescribeWindow(found);
            _measures[name + "_no_meio"] = intruder;
            if (!intruder.Contains(" de explorer,", StringComparison.Ordinal)) SetWindowPos(found, bottom, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        return clear;
    }

    private static bool IsInSight(nint window)
    {
        const uint root = 2;
        return new[] { Split - 180, Split - 7, Split + 6, Split + 178 }.All(x => GetAncestor(WindowFromPoint(new() { X = x, Y = EmptyTop + 15 }), root) == window);
    }

    private static FolderView Look()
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

    private static double Average(nint screen, int left, int width)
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

    /// <summary>
    /// O desfoque do painel flutuante neste Windows, com a mesma janela que ele usa, sob uma janela transparente como a dele. O painel inteiro
    /// é medido no autoteste do aplicativo.
    /// </summary>
    private async Task PanelBlurAsync()
    {
        await FollowAsync(new()).ConfigureAwait(false); // Garante a linha de interface.
        Window? panel = null;
        BackdropWindow? blur = null;
        nint above = 0;
        var back = await (await _interface!.InvokeAsync(() => OpenComparisonAsync("painel_45"))).ConfigureAwait(false);
        var behind = back.Handle;
        await _interface.InvokeAsync(() =>
        {
            panel = new() { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, ShowInTaskbar = false, ShowActivated = false, Left = Split - 220, Top = EmptyTop - 40, Width = 440, Height = 110, Topmost = true,
                Background = new SolidColorBrush(Color.FromArgb(115, 0x1F, 0x1F, 0x1F)) };
            panel.Show();
            above = new WindowInteropHelper(panel).Handle;
        });
        try
        {
            var sharp = await SeeAsync("painel_45_sem_desfoque").ConfigureAwait(false);
            Check(sharp.Through is > 0.5 and < 0.6 && sharp.Edge > 0.85, $"painel: sem desfoque, só a opacidade ({sharp})");
            await _interface.InvokeAsync(() =>
            {
                blur = BackdropWindow.TryCreate();
                if (blur is null) return;
                blur.Amount = 15;
                blur.Follow(above, 14);
            });
            Check(blur is not null, "painel: o Windows aceitou o desfoque");
            if (blur is null) return;
            var view = await SeeAsync("painel_45_desfoque").ConfigureAwait(false);
            await PhotoAsync("barra-painel-desfoque").ConfigureAwait(false);
            Check(view.Through is > 0.3 and < 0.65 && view.Edge < 0.5, $"painel: desfoque de verdade do que está atrás ({view})");
        }
        finally
        {
            await _interface.InvokeAsync(() =>
            {
                blur?.Dispose();
                panel?.Close();
                back.Close();
            });
        }

        async Task<FolderView> SeeAsync(string name)
        {
            for (var i = 0; i < 12; i++)
            {
                await _interface!.InvokeAsync(() =>
                {
                    SetWindowPos(above, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                    blur?.Follow(above, 14);
                    SetWindowPos(behind, blur?.Handle ?? above, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                });
                await Task.Delay(1000).ConfigureAwait(false);
                if (!InSight()) continue;
                var view = Look();
                if (!InSight()) continue;
                _measures[name] = view.ToString();
                return view;
            }

            throw new InvalidOperationException(name + ": outra janela cobriu a medição em todas as tentativas.");

            bool InSight() => IsInSight(above) && HasReference(back, name, EmptyTop - 50, Split - 180, Split + 178);
        }
    }

    /// <summary>
    /// A barra de verdade, desenhada pelo módulo, e o fundo do painel sobre a mesma janela preta e branca, com a divisa no mesmo lugar. As duas
    /// são lidas ponto a ponto na tela: precisam ter a mesma cor, a mesma opacidade e o mesmo desfoque.
    /// </summary>
    private async Task PanelMatchAsync()
    {
        const int reach = 90;
        var split = 0; // No espaço livre à esquerda do primeiro botão, que muda com a largura da tela e quando o Windows encolhe a barra.
        var bar = FindWindow("Shell_TrayWnd", null);
        ComparisonWindow? back = null;
        Window? panel = null;
        BackdropWindow? blur = null;
        nint above = 0, behind = 0;
        try
        {
            foreach (var (opacity, amount) in new[] { (45, 18), (45, 5), (20, 40), (70, 0) })
            {
                var settings = _settings with { Dock = new DockSettings().Preset(TaskbarMode.Glass, GlassLevel.Light) with { Opacity = opacity, Blur = amount, Hidden = TaskbarItems.Widgets | TaskbarItems.Search | TaskbarItems.TaskView } };
                var name = $"painel_e_barra_{opacity}_{amount}";
                ExpectActive(await _manager.ApplyAsync(settings, null, default).ConfigureAwait(false), name);
                var fill = PanelFill.For(settings, WindowsInterface.IsTaskbarDark, WindowsInterface.HasEffects)!.Value;
                WindowInterop.GetWindowRect(bar, out var area);
                var top = area.Top - 180;
                await Task.Delay(1500).ConfigureAwait(false);
                await _interface!.InvokeAsync(() =>
                {
                    if (panel is null)
                    {
                        panel = new() { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, ShowInTaskbar = false, ShowActivated = false, Left = 0, Top = top, Width = 352, Height = 98, Topmost = true };
                        panel.Show();
                        above = new WindowInteropHelper(panel).Handle;
                    }

                    panel.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(fill.Opacity * 2.55), fill.Red, fill.Green, fill.Blue));
                    blur?.Dispose();
                    blur = fill.Blur > 0 ? BackdropWindow.TryCreate() : null;
                    if (blur is not null) blur.Amount = fill.Blur;
                });
                double[]? ofBar = null, ofPanel = null;
                for (var i = 0; i < 12 && ofPanel is null; i++)
                {
                    if (back is null || !IsFree())
                    {
                        split = (int)Math.Min(150, FirstButton() / 2);
                        _measures[name + "_divisa"] = $"{split}, primeiro botão em {FirstButton():0}";
                        if (split <= reach + 4)
                        {
                            await Task.Delay(1500).ConfigureAwait(false); // Os botões ainda estão se ajeitando.
                            continue;
                        }

                        if (back is { } old) await _interface.InvokeAsync(old.Close);
                        back = await (await _interface.InvokeAsync(() => OpenComparisonAsync(name, split, area.Top - 260, area.Right, area.Bottom - area.Top + 260))).ConfigureAwait(false);
                        behind = back.Handle;
                    }

                    await _interface.InvokeAsync(() =>
                    {
                        SetWindowPos(above, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                        blur?.Follow(above, 14);
                        SetWindowPos(behind, bar, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // Atrás da barra e, por isso, também do painel.
                        SetWindowPos(above, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                        blur?.Follow(above, 14);
                    });
                    await Task.Delay(1500).ConfigureAwait(false);
                    var middle = (area.Top + area.Bottom) / 2;
                    if (!InSight()) continue;
                    (ofBar, ofPanel) = (Profile(middle), Profile(top + 49));
                    if (!InSight()) (ofBar, ofPanel) = (null, null);

                    // Entre o painel e a barra e logo acima do painel aparece a própria imagem de comparação.
                    bool InSight() => IsFree() && Shows(bar, middle) && Shows(above, top + 49) && HasReference(back, name, area.Top - 8, split - reach, split + reach)
                        && HasReference(back, name, top + 98 + 8, split - reach, split + reach) && HasReference(back, name, top - 8, split - reach, split + reach);
                }

                if (opacity == 45 && amount == 18) await PhotoAsync("barra-e-painel").ConfigureAwait(false);
                if (ofBar is null || ofPanel is null)
                {
                    Check(false, $"{name}: a barra e o painel ficaram à vista");
                    continue;
                }

                var difference = ofBar.Zip(ofPanel, (a, b) => Math.Abs(a - b)).ToList();
                _measures[name] = $"maior diferença {difference.Max():0.0} de 255, média {difference.Average():0.0}; barra {Describe(ofBar)}; painel {Describe(ofPanel)}";
                Check(difference.Max() < 8, $"{name}: o painel fica igual à barra ({_measures[name]})");
            }
        }
        finally
        {
            await _interface!.InvokeAsync(() =>
            {
                blur?.Dispose();
                panel?.Close();
                back?.Close();
            });
        }

        static double FirstButton() => Elements().Select(e => e.Current.BoundingRectangle.Left).DefaultIfEmpty().Min();

        bool IsFree() => FirstButton() > split + reach + 4;

        bool Shows(nint window, int y) => new[] { split - reach, split, split + reach }.All(x => GetAncestor(WindowFromPoint(new() { X = x, Y = y }), 2) == window);

        // Média de três linhas a cada 6 pontos, de um lado ao outro da divisa.
        double[] Profile(int y)
        {
            var screen = GetDC(0);
            try
            {
                return [.. Enumerable.Range(0, (2 * reach / 6) + 1).Select(i => new[] { y - 4, y, y + 4 }.Average(line =>
                {
                    var color = GetPixel(screen, split - reach + (6 * i), line);
                    return ((color & 255) + ((color >> 8) & 255) + ((color >> 16) & 255)) / 3.0;
                }))];
            }
            finally
            {
                _ = ReleaseDC(0, screen);
            }
        }

        static string Describe(double[] values) => string.Join(" ", values.Where((_, i) => i % 3 == 0).Select(v => $"{v:0}"));
    }

    private Task<ComparisonWindow> OpenComparisonAsync(string name, double split = Split, double top = 0, double width = 1440, double height = 740) =>
        ComparisonWindow.OpenAsync(0, top, split, width, height, problem => _measures[name + "_comparacao"] = problem);

    /// <summary>O Explorador pode manter janelas de pastas escondidas, prontas para abrir mais rápido: só a que está à vista serve.</summary>
    private static nint VisibleFolder()
    {
        for (nint window = 0; (window = FindWindowEx(0, window, "CabinetWClass", null)) != 0;)
            if (IsWindowVisible(window) != 0) return window;
        return 0;
    }

    private static async Task CloseFoldersAsync()
    {
        const uint close = 0x0010;
        for (var i = 0; i < 10 && VisibleFolder() is var window and not 0; i++)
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

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string type, string? title);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsHungAppWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetClassName(nint window, [Out] char[] name, int size);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(ScreenPoint point);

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
