using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Glass;
using T9Boost.Core.Performance;
using T9Boost.Windows.Glass;

namespace T9Boost.App;

/// <summary>
/// O painel acompanhando o Windows Glass, medido na tela de verdade: atrás dele fica uma janela metade preta, metade branca, e a cor vista
/// através do painel mostra a opacidade e o desfoque reais. O estado "ativo" é gravado pelo teste; o Windhawk de verdade é testado à parte.
/// </summary>
internal sealed partial class SelfTest
{
    private sealed record PanelView(double Black, double White, double BeforeSplit, double AfterSplit, double Brightest, double Darkest)
    {
        public double Through => (White - Black) / 255;

        /// <summary>Perto de 1 com a borda nítida atrás do painel e de 0 com ela desfocada.</summary>
        public double Edge => White - Black < 8 ? 0 : (AfterSplit - BeforeSplit) / (White - Black);
        public override string ToString() => $"sobre preto {Black:0}, sobre branco {White:0}, passa {Through:0.00}, borda {Edge:0.00}, texto de {Darkest:0} a {Brightest:0}";
    }

    private async Task PanelGlassAsync()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return; // Troca o tema da barra por alguns segundos.
        const string personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        using var theme = Registry.CurrentUser.CreateSubKey(personalize);
        var (taskbar, transparency) = (theme.GetValue("SystemUsesLightTheme"), theme.GetValue("EnableTransparency"));
        var state = new GlassStateStore(Path.Combine(services.Paths.DataDirectory, "Glass"));
        var overlay = services.Settings.Current.Overlay;
        ComparisonWindow? behind = null;
        (int Left, int Top, int Right, int Bottom) place = default;
        try
        {
            theme.SetValue("SystemUsesLightTheme", 0);
            _measures["placa_de_video"] = GraphicsCard.Exists;
            WindowsInterface.Transparency = 1;
            app.Model.Navigate("Home");
            Configure(o => o with { Corner = ScreenCorner.Free, X = 0.4, Y = 0.4, OpacityPercent = 85, ScalePercent = 100 });
            await Task.Delay(400);
            place = Panel.Bounds;
            behind = await OpenComparisonAsync(place);
            await Task.Delay(300);
            var original = Look("original");
            var size = (Panel.ActualWidth, Panel.ActualHeight);
            Expect(Panel.Blur is null, "O painel abriu o desfoque com o Windows Glass desativado.");
            Expect(original.Through is > 0.1 and < 0.2 && original.Brightest > 200, $"A aparência original do painel mudou: {original}");

            state.Update(_ => new() { Active = true, Host = GlassHostKind.Own });
            foreach (var (name, mode, opacity, blur, tint) in new[]
                     {
                         ("vidro_45", TaskbarMode.Glass, 45, 0, 0x1F), ("vidro_45_desfoque", TaskbarMode.Glass, 45, 30, 0x1F), ("vidro_20_desfoque_leve", TaskbarMode.Glass, 20, 7, 0x1F),
                         ("vidro_0_desfoque", TaskbarMode.Glass, 0, 15, 0x1F), ("vidro_100", TaskbarMode.Glass, 100, 15, 0x1F), ("dock_30", TaskbarMode.Dock, 30, 0, 0x1F), ("dock_30_desfoque", TaskbarMode.Dock, 30, 30, 0x1F),
                         ("dock_escuro_60", TaskbarMode.DarkDock, 60, 0, 0x0C), ("transparente", TaskbarMode.Transparent, 0, 0, 0), ("so_icones", TaskbarMode.IconsOnly, 0, 0, 0),
                     })
            {
                await UseAsync(new DockSettings().Preset(mode, GlassLevel.Light) with { Opacity = opacity, Blur = blur });
                var view = Look(name);
                Expect(Panel.Bounds == place && size == (Panel.ActualWidth, Panel.ActualHeight), $"{name}: o painel mudou de tamanho ou de lugar.");
                Expect(view.Brightest > original.Brightest - 12, $"{name}: a transparência alcançou os textos ({view}).");
                Expect(Panel.FindName("Logo") is Image { IsVisible: true, Opacity: 1 }, $"{name}: o logotipo mudou.");
                Expect((Panel.Blur is not null) == (blur > 0), $"{name}: o desfoque não corresponde ao ajuste.");
                if (blur == 0)
                {
                    var clear = 0.86 * (1 - opacity / 100.0); // Descontado o véu.
                    Expect(Math.Abs(view.Through - clear) < 0.05 && Math.Abs(view.Black - tint * opacity / 100.0 - 128 * 0.14 * (1 - opacity / 100.0)) < 8, $"{name}: opacidade ou cor diferente da pedida ({view}).");
                    Expect(view.Edge > 0.85, $"{name}: o fundo deveria estar nítido ({view}).");
                }
                else if (opacity == 100) Expect(view.Through < 0.04, $"{name}: o fundo não ficou inteiro ({view}).");
                else if (blur >= 15) Expect(view.Through > 0.25 && view.Edge < 0.5, $"{name}: sem desfoque de verdade ({view}).");
                else Expect(view.Edge is > 0.3 and < 0.95, $"{name}: o desfoque leve não ficou entre o nítido e o inteiro ({view}).");
                // Preto liso e branco liso atrás: o painel precisa aparecer nos dois, pelo fundo e pelo contorno.
                Expect(view is { Black: >= 10, White: <= 245 }, $"{name}: o fundo do painel some ({view}).");
                if (mode != TaskbarMode.Dock)
                {
                    var (dark, bright) = (Tone(place.Left + 60, place.Bottom - 1), Tone(place.Right - 60, place.Bottom - 1));
                    _measures["painel_contorno_" + name] = $"{dark} sobre preto, {bright} sobre branco";
                    Expect(dark >= 35 && bright <= 230, $"{name}: o contorno do painel some ({dark} sobre preto, {bright} sobre branco).");
                }

                CaptureScreen("painel-vidro-" + name.Replace('_', '-'));
            }

            await PanelInputAsync(place);
            await PanelPageAsync(original);

            // Tema claro da barra: fundo claro com textos escuros.
            theme.SetValue("SystemUsesLightTheme", 1);
            await UseAsync(new DockSettings { Opacity = 70, Blur = 0 });
            var light = Look("vidro_claro_70");
            Expect(light.White > 220 && light.Darkest < 70, $"Sobre a barra clara, os textos não ficaram escuros ({light}).");
            CaptureScreen("painel-vidro-claro");
            theme.SetValue("SystemUsesLightTheme", 0);

            // Sem os efeitos de transparência do Windows, a cor fica inteira, como na barra.
            WindowsInterface.Transparency = 0;
            await UseAsync(new DockSettings { Opacity = 45, Blur = 15 });
            Expect(Panel.Blur is null && Look("sem_transparencia_do_windows").Through < 0.04, "O painel ignorou os efeitos de transparência desligados.");
            WindowsInterface.Transparency = 1;

            // Sem placa de vídeo e sem o ajuste que obriga o Windows a desenhar o efeito, como em um PC assim: cor inteira, nunca um painel preto.
            using (var dwm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\DWM", writable: true)!)
            {
                var forced = dwm.GetValue("ForceEffectMode");
                Expect(!GraphicsCard.Exists && forced is 2, $"A máquina de teste mudou: placa de vídeo {GraphicsCard.Exists}, efeito obrigatório {forced ?? "ausente"}.");
                dwm.SetValue("ForceEffectMode", 0);
                await UseAsync(new DockSettings { Opacity = 40, Blur = 15 });
                Expect(services.PanelGlass.Fill is { Opacity: 100, Blur: 0 } && Panel.Blur is null, "Sem placa de vídeo, o painel não usou a cor inteira.");
                dwm.SetValue("ForceEffectMode", forced ?? 0);
            }

            await PanelCostAsync();

            // Fechar e abrir o T9Boost: a aparência vem do que está gravado.
            await UseAsync(new DockSettings { Opacity = 45, Blur = 15 });
            using (var reopened = new PanelGlass(services.Glass, services.Settings, services.Guard)) Expect(reopened.Fill == services.PanelGlass.Fill && reopened.Fill is { Opacity: 45, Blur: 15 }, "A aparência do painel não voltou ao reabrir.");
            services.Overlay.Close();
            services.Overlay.Open();
            await Task.Delay(700);
            Raise();
            Expect(Panel.Blur is not null && Look("reaberto").Edge < 0.5, "O painel reaberto voltou sem o vidro.");

            await PanelInGameAsync(state, Look);

            // Desativar pela própria página devolve a aparência original na hora, antes mesmo de o Windows terminar.
            await UseAsync(new DockSettings { Opacity = 20, Blur = 15 });
            app.Model.Navigate("Glass");
            await UntilAsync(() => ((PersonalizationViewModel)app.Model.Page).Glass.IsOn, 10);
            var clock = Stopwatch.StartNew();
            var closing = ((PersonalizationViewModel)app.Model.Page).Glass.TurnOffAsync();
            Expect(services.PanelGlass.Fill is null && Panel.Blur is null, "Desativar o Windows Glass não devolveu o painel na hora.");
            _measures["painel_vidro_desativar_ms"] = clock.ElapsedMilliseconds;
            await closing;
            await Task.Delay(400);
            var restored = Look("desativado");
            Expect(services.PanelGlass.Fill is null && Math.Abs(restored.Black - original.Black) < 4 && Math.Abs(restored.White - original.White) < 4, $"Depois de desativar, o painel ficou diferente do original ({restored}).");
        }
        finally
        {
            behind?.Close();
            state.Update(_ => new());
            services.Settings.Update(s => s with { Glass = new(), Overlay = overlay });
            Restore(theme, "SystemUsesLightTheme", taskbar);
            WindowsInterface.Transparency = transparency as int? ?? 1;
            Restore(theme, "EnableTransparency", transparency);
        }

        app.Model.Navigate("Home");
        app.Window!.Activate();
        await Task.Delay(400);

        PanelView Look(string name)
        {
            Expect(behind!.IsDrawn(place.Top - 100), $"{name}: a janela de comparação não está na tela, e a medição não vale.");
            var view = View();
            _measures["painel_" + name] = view.ToString();
            return view;
        }

        static void Restore(RegistryKey key, string name, object? value)
        {
            if (value is null) key.DeleteValue(name, throwOnMissingValue: false);
            else key.SetValue(name, value);
        }
    }

    /// <summary>
    /// Com um jogo aberto e quase sem opacidade: na frente do jogo, uma cor translúcida; olhando outra janela, o vidro inteiro. Nunca só as
    /// letras. A troca vem do aviso do Windows, com um programa de verdade no papel do jogo.
    /// </summary>
    private async Task PanelInGameAsync(GlassStateStore state, Func<string, PanelView> look)
    {
        var glass = services.PanelGlass;
        var processes = glass.GameProcesses;
        using var program = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = false })!;
        try
        {
            await UntilAsync(() =>
            {
                program.Refresh();
                return program.MainWindowHandle != 0;
            }, 20);
            var (game, other) = (program.MainWindowHandle, new WindowInteropHelper(app.Window!).Handle);
            Expect(game != 0, "O programa que faz o papel do jogo não abriu.");
            // Pequeno e fora da área medida: só a janela em primeiro plano importa aqui.
            WindowInterop.SetWindowPos(game, 0, 0, 0, 300, 200, WindowInterop.KeepOrder | WindowInterop.WithoutActivating);
            glass.GameProcesses = () => [program.Id];
            state.Update(s => s with { Suspended = true });
            await UseAsync(new DockSettings { Opacity = 0, Blur = 15 });
            for (var i = 0; i < 2; i++)
            {
                await FrontAsync(game);
                Raise();
                Expect(glass.IsHeldByGame && Panel.Blur is null && look("jogo_na_frente").Through is > 0.3 and < 0.5, "Com o jogo na frente, o painel não ficou translúcido.");
                await FrontAsync(other);
                Raise();
                Expect(!glass.IsHeldByGame && Panel.Blur is not null && look("jogo_atras") is { Edge: < 0.5, Through: > 0.25 }, "Com o jogo aberto atrás de outra janela, o painel ficou sem o vidro.");
            }

            CaptureScreen("painel-vidro-jogo-atras");
        }
        finally
        {
            glass.GameProcesses = processes;
            state.Update(s => s with { Suspended = false });
            program.Kill();
        }

        async Task FrontAsync(nint window)
        {
            for (var i = 0; i < 20 && GetForegroundWindow() != window; i++)
            {
                WindowInterop.SetForegroundWindow(window);
                await Task.Delay(150);
            }

            Expect(GetForegroundWindow() == window, "O teste não conseguiu trazer a janela para a frente.");
            await Task.Delay(700);
        }
    }

    /// <summary>Grava o ajuste como a página faz. Quem avisa o painel é o próprio evento das preferências.</summary>
    private async Task UseAsync(DockSettings dock)
    {
        services.Settings.Update(s => s with { Glass = s.Glass with { Enabled = true, Dock = dock } });
        await Task.Delay(700);
    }

    /// <summary>Com o fundo invisível, o painel ainda precisa receber o clique, ser arrastado e, quando pedido, deixar o clique passar.</summary>
    private async Task PanelInputAsync((int Left, int Top, int Right, int Bottom) place)
    {
        await UseAsync(new DockSettings { Opacity = 0, Blur = 15 });
        var blur = Panel.Blur;
        Expect(blur is not null, "Opacidade 0% com desfoque ficou sem o desfoque.");
        if (blur is null) return;
        var handle = blur.Handle;
        int x = place.Left + 60, y = place.Top + 17;
        Expect(WindowFromPoint(new() { X = x, Y = y }) == Panel.Handle, "Com opacidade 0%, o painel não recebe mais o clique.");
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, 0);
        for (var i = 0; i < 40 && !Panel.IsMouseCaptured; i++) await Task.Delay(50);
        for (var i = 1; i <= 10; i++)
        {
            SetCursorPos(x + 6 * i, y + 4 * i);
            await Task.Delay(15);
        }

        Expect(Together(), "O desfoque não acompanhou o arraste do painel.");
        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(400);
        Expect(Panel.Bounds.Left == place.Left + 60 && Panel.Bounds.Top == place.Top + 40, "Com opacidade 0%, o painel não foi arrastado.");
        Configure(o => o with { ClickThrough = true });
        await Task.Delay(300);
        var below = WindowFromPoint(new() { X = x + 60, Y = y + 40 });
        Expect(below != Panel.Handle && below != blur.Handle, "Com a passagem de cliques, o vidro do painel segurou o clique.");
        Configure(o => o with { ClickThrough = false });
        PanelModel.ToggleMinimizedCommand.Execute(null);
        await Task.Delay(400);
        Expect(Together(), "O desfoque não acompanhou o painel minimizado.");
        PanelModel.ToggleMinimizedCommand.Execute(null);
        Configure(o => o with { ScalePercent = 150 });
        await Task.Delay(400);
        Expect(Together(), "O desfoque não acompanhou o tamanho do painel.");
        Configure(o => o with { ScalePercent = 100, Corner = ScreenCorner.Free, X = 0.4, Y = 0.4 });
        await Task.Delay(300);
        services.Overlay.Close();
        await Task.Delay(300);
        Expect(IsWindow(handle) == 0, "Fechar o painel deixou a janela do desfoque.");
        services.Overlay.Open();
        await Task.Delay(700);
        Raise();

        bool Together() => Panel.Blur is { } b && WindowInterop.GetWindowRect(b.Handle, out var r) && (r.Left, r.Top, r.Right, r.Bottom) == Panel.Bounds && IsAbove(Panel.Handle, b.Handle);
    }

    /// <summary>Na página Glass &amp; Dock, cada ajuste chega ao painel antes de "Aplicar"; descartar ou sair devolve o que está em vigor.</summary>
    private async Task PanelPageAsync(PanelView original)
    {
        await UseAsync(new DockSettings { Opacity = 45, Blur = 0 });
        app.Model.Navigate("Glass");
        ((PersonalizationViewModel)app.Model.Page).SetTabCommand.Execute("Glass");
        var page = ((PersonalizationViewModel)app.Model.Page).Glass;
        await UntilAsync(() => page.IsOn, 10);
        Expect(page.IsOn && !page.HasDockChanges, "A página não leu o Windows Glass como ligado.");
        page.DockOpacity = 80;
        Expect(services.PanelGlass.Fill is { Opacity: 80 }, "Mover a opacidade na página não mudou o painel na hora.");
        page.DockBlur = 20;
        Expect(services.PanelGlass.Fill is { Opacity: 80, Blur: 20 } && Panel.Blur is not null, "Mover o desfoque na página não mudou o painel na hora.");
        Expect(services.Settings.Current.Glass.Dock is { Opacity: 45, Blur: 0 }, "A prévia gravou um ajuste que não foi aplicado.");
        await Task.Delay(300);
        Capture("painel-vidro-pagina");
        page.DiscardDockCommand.Execute(null);
        Expect(services.PanelGlass.Fill is { Opacity: 45, Blur: 0 }, "Descartar não devolveu o painel ao ajuste em vigor.");
        page.DockOpacity = 10;
        app.Model.Navigate("Settings");
        Expect(services.PanelGlass.Fill is { Opacity: 45 }, "Sair da página deixou a prévia no painel.");
        await Task.Delay(300);
        Expect(app.Model.Page is SettingsViewModel { Overlay.HasOwnOpacity: false }, "As configurações não dizem que a opacidade vem do Windows Glass.");
        Scroll(app.Window!, 420);
        await Task.Delay(200);
        Capture("painel-vidro-configuracoes");
        // Barra no modo Original: o painel também fica original.
        services.Settings.Update(s => s with { Glass = s.Glass with { Parts = [GlassPart.Explorer] } });
        await Task.Delay(500);
        Expect(services.PanelGlass.Fill is null && Math.Abs(View().Black - original.Black) < 4, "Com a barra original, o painel não ficou original.");
        services.Settings.Update(s => s with { Glass = s.Glass with { Parts = new GlassSettings().Parts } });
        await Task.Delay(300);
    }

    /// <summary>O custo do desfoque nesta máquina, sem placa de vídeo: aqui o Windows desenha tudo no processador, o pior caso.</summary>
    private async Task PanelCostAsync()
    {
        await UseAsync(new DockSettings { Opacity = 45, Blur = 15 });
        for (var i = 0; i < 5; i++) await ToggleAsync();
        var process = Process.GetCurrentProcess();
        var (objects, handles, memory) = (Objects(), process.HandleCount, PrivateMegabytes());
        for (var i = 0; i < 30; i++) await ToggleAsync();
        await Task.Delay(500);
        process.Refresh();
        var (added, opened, grown) = (Objects() - objects, process.HandleCount - handles, PrivateMegabytes() - memory);
        _measures["painel_vidro_30_trocas"] = $"{added} objetos, {opened} identificadores, {grown:0.0} MB";
        Expect(added < 15 && opened < 60 && grown < 15, $"Ligar e desligar o desfoque 30 vezes deixou {added} objetos, {opened} identificadores e {grown:0.0} MB.");

        if (Environment.GetEnvironmentVariable("T9BOOST_JOGO_DE_TESTE") is not { Length: > 0 } source) throw new InvalidOperationException("Falta T9BOOST_JOGO_DE_TESTE.");
        // Outro nome: este programa só marca o ritmo e não deve ser tomado pelo jogo do CS2 Boost.
        var folder = Directory.CreateDirectory(Path.Combine(output, "ritmo")).FullName;
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file) == "cs2.exe" ? "ritmo.exe" : Path.GetFileName(file)), overwrite: true);
        var count = Path.Combine(folder, "quadros.txt");
        using var game = Process.Start(new ProcessStartInfo(Path.Combine(folder, "ritmo.exe"), $"livre \"{count}\"") { UseShellExecute = false })!;
        try
        {
            await UntilAsync(() => File.Exists(count), 20);
            Configure(o => o with { Corner = ScreenCorner.Free, X = 0.05, Y = 0.1 }); // Sobre a janela que muda a cada quadro.
            // Alternado, para uma oscilação da máquina não cair só de um lado.
            List<(double Fps, double App, double Dwm)> without = [], with = [];
            for (var i = 0; i < 3; i++)
            {
                without.Add(await CostAsync(0));
                with.Add(await CostAsync(15));
            }

            _measures["painel_custo_sem_desfoque"] = Describe(without);
            _measures["painel_custo_com_desfoque"] = Describe(with);
            _measures["memoria_painel_vidro_mb"] = PrivateMegabytes();
            Expect(with.Average(c => c.App) < without.Average(c => c.App) + 1, "O desfoque aumentou o uso de processador do próprio T9Boost.");
        }
        finally
        {
            game.Kill(); // Aberto por este autoteste.
            await game.WaitForExitAsync();
            Configure(o => o with { Corner = ScreenCorner.Free, X = 0.4, Y = 0.4 });
            await Task.Delay(300);
        }

        async Task ToggleAsync()
        {
            foreach (var blur in new[] { 0, 15 })
            {
                Panel.Apply(services.PanelGlass.Fill!.Value with { Blur = blur });
                await Task.Delay(40);
            }
        }

        int Objects() => (int)(GetGuiResources(process.Handle, 0) + GetGuiResources(process.Handle, 1));

        async Task<(double, double, double)> CostAsync(int blur)
        {
            await UseAsync(new DockSettings { Opacity = 45, Blur = blur });
            var (frames, ticks) = Frames();
            var compositor = Compositor();
            var cpu = await CpuAsync(TimeSpan.FromSeconds(4));
            var used = Compositor() - compositor;
            var (after, now) = Frames();
            return ((after - frames) / ((now - ticks) / (double)Stopwatch.Frequency), cpu, 100 * used.TotalSeconds / 4 / Environment.ProcessorCount);
        }

        (long, long) Frames()
        {
            for (var i = 0; ; i++)
                try
                {
                    var parts = File.ReadAllText(count).Split(' ');
                    return (long.Parse(parts[0], CultureInfo.InvariantCulture), long.Parse(parts[1], CultureInfo.InvariantCulture));
                }
                catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(10); // O arquivo estava sendo trocado.
                }
        }

        static TimeSpan Compositor()
        {
            var total = TimeSpan.Zero;
            foreach (var dwm in Process.GetProcessesByName("dwm"))
                using (dwm)
                    try
                    {
                        total += dwm.TotalProcessorTime;
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        // Sem acesso à sessão de outro usuário.
                    }

            return total;
        }

        static string Describe(List<(double Fps, double App, double Dwm)> costs) =>
            $"{costs.Average(c => c.Fps):0} FPS ({string.Join(", ", costs.Select(c => $"{c.Fps:0}"))}), T9Boost {costs.Average(c => c.App):0.00}% e Windows (dwm) {costs.Average(c => c.Dwm):0.00}% do processador";
    }

    /// <summary>Janela metade preta, metade branca, com a divisa no meio do painel.</summary>
    private async Task<ComparisonWindow> OpenComparisonAsync((int Left, int Top, int Right, int Bottom) place)
    {
        var scale = (place.Right - place.Left) / Panel.ActualWidth;
        double left = place.Left / scale - 200, top = place.Top / scale - 150, split = (place.Left + place.Right) / 2.0 / scale - left;
        var window = await ComparisonWindow.OpenAsync(left, top, split, split * 2, 420, problem => _measures["painel_comparacao"] = problem);
        _behind = window.Handle;
        Raise();
        return window;
    }

    private nint _behind;

    /// <summary>Deixa a janela de duas cores logo abaixo do painel e do desfoque dele.</summary>
    private void Raise() => WindowInterop.SetWindowPos(_behind, Panel.Blur?.Handle is { } blur and not 0 ? blur : Panel.Handle, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

    /// <summary>Tom de cinza de um ponto da tela.</summary>
    private static int Tone(int x, int y)
    {
        var screen = GetDC(0);
        var color = GetPixel(screen, x, y);
        _ = ReleaseDC(0, screen);
        return (int)((color & 255) + ((color >> 8) & 255) + ((color >> 16) & 255)) / 3;
    }

    /// <summary>Lê a tela: o fundo na faixa vazia acima dos textos, e os textos na coluna do processador e nas da placa de vídeo e da memória.</summary>
    private PanelView View()
    {
        var (left, top, right, bottom) = Panel.Bounds;
        var scale = (right - left) / Panel.ActualWidth;
        int width = right - left, height = bottom - top, middle = width / 2;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var previous = SelectObject(memory, bitmap);
        try
        {
            BitBlt(memory, 0, 0, width, height, screen, left, top, 0x40CC0020);
            var texts = Values(At(100), At(170) - At(100), At(9), At(40) - At(9));
            var others = Values(middle + At(12), At(150), At(9), At(40) - At(9));
            return new(Median(middle - At(105), At(30)), Median(middle + At(65), At(30)), Median(middle - 6, 4), Median(middle + 3, 4), texts[^20], others[20]);
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }

        int At(double value) => (int)Math.Round(value * scale);

        double Median(int x, int length)
        {
            var values = Values(x, length, At(3), At(4));
            return values[values.Count / 2];
        }

        List<int> Values(int x, int length, int y, int lines)
        {
            var values = new List<int>();
            for (var i = x; i < x + length; i++)
                for (var j = y; j < y + lines; j++)
                {
                    var color = GetPixel(memory, i, j);
                    values.Add((int)((color & 255) + ((color >> 8) & 255) + ((color >> 16) & 255)) / 3);
                }

            values.Sort();
            return values;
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
    private static partial int IsWindow(nint window);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetPixel(nint context, int x, int y);
}
