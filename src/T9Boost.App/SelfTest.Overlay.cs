using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Games;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>
/// Painel flutuante na janela real, com mouse e teclado de verdade. As cores térmicas usam leituras escolhidas pelo teste, porque
/// a máquina da integração contínua não tem sensores; elas nunca passam pelo monitoramento.
/// </summary>
internal sealed partial class SelfTest
{
    private OverlayWindow Panel => services.Overlay.Window ?? throw new InvalidOperationException("O painel não está aberto.");
    private OverlayViewModel PanelModel => (OverlayViewModel)Panel.DataContext;

    private void Configure(Func<OverlaySettings, OverlaySettings> change) => services.Settings.Update(s => s with { Overlay = change(s.Overlay) });

    private async Task OverlayAsync()
    {
        app.Model.Navigate("Home");
        app.Window!.Activate();
        await Task.Delay(500);
        var focused = GetForegroundWindow();
        ((HomeViewModel)app.Model.Page).TogglePanelCommand.Execute(null);
        await Task.Delay(2500);
        Expect(services.Overlay.IsOpen && Panel.IsVisible, "O botão do painel inicial não abriu o painel flutuante.");
        Expect(GetForegroundWindow() == focused, "O painel tirou o foco da janela ativa ao abrir.");
        Expect((Panel.NativeStyle & 0x08000088) == 0x08000088, $"O painel não está sempre visível e sem ativação: {Panel.NativeStyle:X}");
        Expect(Panel.FindName("Logo") is Image { Source: BitmapSource { PixelWidth: > 0 }, IsVisible: true }, "O logotipo oficial não aparece no painel.");
        Expect(PanelModel.FpsDetail == "Desktop", $"Sem jogo, o painel identifica o FPS como {PanelModel.FpsDetail}.");
        Expect(PanelModel.Memory.EndsWith('%') && PanelModel.Cpu.EndsWith('%'), "O painel não recebeu as leituras do monitoramento.");
        _measures["painel_tamanho"] = $"{Panel.ActualWidth:0}x{Panel.ActualHeight:0}";
        Expect(Panel.ActualWidth is > 330 and < 370 && Panel.ActualHeight is > 40 and < 52, $"Tamanho inicial do painel fora do pedido: {Panel.ActualWidth:0}x{Panel.ActualHeight:0}");

        await PositionAsync();
        await InputAsync(focused);
        await PanelMagnetAsync();
        await AppearanceAsync();
        await PanelGlassAsync();
        await DesktopFramesAsync();
        await CpuTemperatureAsync();
        await LifecycleAsync();
    }

    private async Task PositionAsync()
    {
        var screen = Screens.All().First(s => s.IsPrimary);
        foreach (var corner in Enum.GetValues<ScreenCorner>())
        {
            Configure(o => o with { Corner = corner, X = 0.5, Y = 0.5 });
            await Task.Delay(250);
            var b = Panel.Bounds;
            var expected = OverlayPlacement.Resolve(services.Settings.Current.Overlay, screen, b.Right - b.Left, b.Bottom - b.Top);
            Expect((b.Left, b.Top) == expected, $"Posição {corner}: {b.Left},{b.Top} em vez de {expected}.");
        }

        var normal = Panel.Bounds;
        Configure(o => o with { ScalePercent = 150 });
        await Task.Delay(300);
        var ratio = (Panel.Bounds.Right - Panel.Bounds.Left) / (double)(normal.Right - normal.Left);
        Expect(ratio is > 1.45 and < 1.55, $"O tamanho de 150% resultou em {ratio:0.00}x.");
        Configure(o => o with { ScalePercent = 100, OpacityPercent = 40 });
        await Task.Delay(200);
        Expect(Math.Abs(((Border)Panel.FindName("Backdrop")).Opacity - 0.4) < 0.01, "A opacidade escolhida não foi aplicada.");
        Configure(o => o with { OpacityPercent = 85, ClickThrough = true, AlwaysOnTop = false });
        await Task.Delay(200);
        Expect((Panel.NativeStyle & 0x28) == 0x20, "A passagem de cliques ou o modo não fixado não foi aplicado.");
        Configure(o => o with { ClickThrough = false, AlwaysOnTop = true });
        await Task.Delay(200);
        Expect((Panel.NativeStyle & 0x28) == 0x08, "O painel não voltou a receber cliques.");
    }

    /// <summary>Clique, arraste e atalho enviados pelo Windows, como os do usuário.</summary>
    private async Task InputAsync(nint focused)
    {
        app.Window!.Activate();
        await Task.Delay(200);
        var b = Panel.Bounds;
        int x = b.Left + 90, y = b.Bottom - 20;
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, 0);
        for (var i = 0; i < 40 && !Panel.IsMouseCaptured; i++) await Task.Delay(50);
        for (var i = 1; i <= 10; i++)
        {
            SetCursorPos(x - 12 * i, y + 5 * i);
            await Task.Delay(20);
        }

        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(400);
        var moved = Panel.Bounds;
        Expect(moved.Left == b.Left - 120 && moved.Top == b.Top + 50, $"O arraste levou o painel de {b.Left},{b.Top} para {moved.Left},{moved.Top}.");
        Expect(GetForegroundWindow() == focused, "Clicar e arrastar o painel tirou o foco da janela ativa.");
        Expect(services.Settings.Current.Overlay.Corner == ScreenCorner.Free, "A posição livre não foi memorizada.");

        Expect(services.Overlay.IsHotkeyRegistered, "O atalho padrão não foi registrado.");
        PressHotkey();
        await Task.Delay(600);
        Expect(!services.Overlay.IsOpen, "O atalho não ocultou o painel.");
        PressHotkey();
        await Task.Delay(1500);
        Expect(services.Overlay.IsOpen && Panel.Bounds.Left == moved.Left && Panel.Bounds.Top == moved.Top, "O painel não voltou na última posição.");
        Expect(GetForegroundWindow() == focused, "O atalho tirou o foco da janela ativa.");
        Expect(HotkeyText.Format(System.Windows.Input.ModifierKeys.None, System.Windows.Input.Key.F5) is null && HotkeyText.Format(System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.A) is null, "O atalho aceita uma tecla usada em jogos.");
    }

    private async Task AppearanceAsync()
    {
        Configure(o => o with { Corner = ScreenCorner.TopRight });
        await Task.Delay(300);
        CapturePanel("painel-1-sem-jogo");
        await StripAsync();
        var memory = services.Performance.Latest!.Sample.Memory;
        foreach (var (name, cpu, gpu, tints) in new[]
                 {
                     ("painel-2-normal", 58.0, 61.0, "Good Good"), ("painel-3-elevada", 84.0, 72.0, "Warn Warn"),
                     ("painel-4-critica", 99.0, 79.0, "Bad Hot"),
                 })
        {
            SensorState Sensor(double celsius, double limit) => new(celsius, celsius - 12, celsius - 5, celsius + 1, [.. Enumerable.Range(0, 60).Select(i => celsius - 12 + i / 5.0)],
                Thermals.Classify(celsius, new(limit, "Leitura de teste")), new(limit, "Leitura de teste"), Throttling: limit - celsius < 2, Alerting: false);
            var sample = new LiveSample { TakenUtc = DateTime.UtcNow, CpuPercent = 47, GpuPercent = 96, Memory = memory, CpuTemperature = cpu, GpuTemperature = gpu, Drives = [new("SSD de teste", 44, 70, 85)] };
            PanelModel.Show(new(sample, new(287, 164, 3.5), new GameActivity("Jogo de teste", null, false), FpsAccess.Ready, Sensor(cpu, 100), Sensor(gpu, 83)));
            Expect($"{PanelModel.CpuTemperature.Tint} {PanelModel.GpuTemperature.Tint}" == tints, $"Cores térmicas de {name}: {PanelModel.CpuTemperature.Tint} {PanelModel.GpuTemperature.Tint}.");
            Expect(PanelModel.CpuTemperature.IsThrottling == (cpu > 98), $"Aviso de redução por temperatura incorreto em {name}.");
            CapturePanel(name);
            if (cpu < 98) continue;
            Configure(o => o with { ShowFrameTime = true, ShowClocks = true, ShowVideoMemory = true, ShowPower = true });
            PanelModel.IsExpanded = true;
            PanelModel.Show(new(sample with { CpuMhz = 4650, GpuMhz = 2610, GpuMemoryUsedBytes = 6L << 30, GpuWatts = 187 }, new(287, 164, 3.5), new GameActivity("Jogo de teste", null, false), FpsAccess.Ready, Sensor(cpu, 100), Sensor(gpu, 83)));
            CapturePanel("painel-5-expandido");
        }

        await Task.Delay(1500);
        CapturePanel("painel-5-expandido-sem-leitura");
        PanelModel.Show(services.Performance.Latest! with { Access = FpsAccess.NeedsPermission });
        Expect(PanelModel is { NeedsPermission: true, Fps: "—" }, "Sem permissão, o painel não ofereceu a autorização.");
        CapturePanel("painel-9-autorizar");
        await AuthorizeAsync();
        PanelModel.ToggleExpandedCommand.Execute(null);
        PanelModel.ToggleMinimizedCommand.Execute(null);
        await Task.Delay(300);
        CapturePanel("painel-6-minimizado");
        Expect(Panel.ActualHeight is > 40 and < 52 && Panel.ActualWidth < 280, $"Minimizado, o painel ficou com {Panel.ActualWidth:0} x {Panel.ActualHeight:0}.");
        PanelModel.ToggleExpandedCommand.Execute(null);
        await Task.Delay(300);
        Expect(!PanelModel.IsMinimized && Panel.ActualWidth > 300, "Mais detalhes não devolveu o painel inteiro.");
        Configure(o => o with { ShowFrameTime = false, ShowClocks = false, ShowVideoMemory = false, ShowPower = false });

        app.Model.Navigate("Settings");
        await Task.Delay(500);
        foreach (var (offset, name) in new[] { (420.0, "painel-7-configuracoes"), (1100.0, "painel-8-configuracoes") })
        {
            Scroll(app.Window!, offset);
            await Task.Delay(300);
            Capture(name);
        }
    }

    /// <summary>Uma faixa só: os botões aparecem com o mouse por cima, e nem eles nem os valores mudam o tamanho ou empurram uma coluna.</summary>
    private async Task StripAsync()
    {
        var controls = (FrameworkElement)Panel.FindName("Controls");
        var (width, height) = (Panel.ActualWidth, Panel.ActualHeight);
        SetCursorPos(5, 600);
        await Task.Delay(500);
        Expect(controls.Opacity < 0.01, "Os botões aparecem sem o mouse no painel.");
        var b = Panel.Bounds;
        SetCursorPos(b.Left + 40, b.Top + 23);
        await UntilAsync(() => controls.Opacity > 0.99, 5);
        Expect(controls.Opacity > 0.99 && (Panel.ActualWidth, Panel.ActualHeight) == (width, height), "Os botões não apareceram com o mouse, ou mudaram o tamanho do painel.");
        CapturePanel("painel-1-com-o-mouse");
        SetCursorPos(5, 600);

        var names = new[] { "CpuColumn", "GpuColumn", "RamColumn" };
        double[] Places() => [.. names.Select(n => ((FrameworkElement)Panel.FindName(n)).TranslatePoint(new(), Panel).X)];
        var places = Places();
        var latest = services.Performance.Latest!;
        foreach (var percent in new[] { 1.0, 100.0 })
        {
            PanelModel.Show(latest with { Sample = latest.Sample with { CpuPercent = percent, GpuPercent = percent }, Activity = new("Um jogo com o nome bem comprido", null, false), Frames = new(percent * 9.99, null, 1) });
            Panel.UpdateLayout();
            Expect(Places().SequenceEqual(places) && Panel.ActualWidth == width, $"Com {percent}%, as colunas saíram do lugar.");
            foreach (var name in names.Prepend("FpsColumn"))
            {
                var column = (StackPanel)Panel.FindName(name);
                var value = (TextBlock)column.Children[0];
                value.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
                Expect(value.DesiredSize.Width <= column.Width, $"{name}: o valor não cabe na coluna ({value.DesiredSize.Width:0} de {column.Width:0}).");
                value.InvalidateMeasure();
            }

            CapturePanel($"painel-1-valores-{percent:0}");
        }
    }

    /// <summary>
    /// Sem jogo, os quadros do Windows; com um jogo, só os dele, pela medição de sempre; ao fechar, os do Windows de novo. O programa que
    /// faz o papel do jogo conta os próprios quadros, e a medição precisa conferir com ele.
    /// </summary>
    private async Task DesktopFramesAsync()
    {
        if (Environment.GetEnvironmentVariable("T9BOOST_JOGO_DE_TESTE") is not { Length: > 0 } source) throw new InvalidOperationException("Falta T9BOOST_JOGO_DE_TESTE.");
        Expect(services.Performance.FpsAccess == FpsAccess.Ready, "A medição não está liberada na máquina de teste.");
        await UntilAsync(() => services.Performance.Latest?.DesktopFps is not null, 60);
        Expect(services.Performance.Latest?.DesktopFps is not null, "O FPS do desktop não apareceu.");
        await Task.Delay(4000);
        _measures["fps_desktop_parado"] = PanelModel.Fps;
        var moving = await MoveWindowAsync(TimeSpan.FromSeconds(8));
        _measures["fps_desktop_movendo_janela"] = string.Join(", ", moving);
        Expect(PanelModel.FpsDetail == "Desktop" && moving.Max() >= 15, $"Movendo uma janela, o desktop ficou em {string.Join(", ", moving)} FPS.");
        await Task.Delay(5000);
        _measures["fps_desktop_parado_de_novo"] = PanelModel.Fps;
        Expect(services.Performance.Latest!.DesktopFps is { } rest && rest < moving.Max() * 0.6, $"Com a tela parada de novo, o FPS não caiu: {PanelModel.Fps}.");
        CapturePanel("painel-15-desktop");

        var folder = Directory.CreateDirectory(Path.Combine(output, "troca")).FullName;
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file) == "cs2.exe" ? "troca.exe" : Path.GetFileName(file)), overwrite: true);
        var (program, count, added) = (Path.Combine(folder, "troca.exe"), Path.Combine(folder, "quadros.txt"), services.Guard.Added);
        var mixed = 0;
        void Watch(PerformanceState state)
        {
            if (state.Activity is not null && state.DesktopFps is not null || state.Activity is null && state.Frames.Current is not null) Interlocked.Increment(ref mixed);
        }

        services.Guard.Added = () => [program];
        services.Performance.Updated += Watch;
        try
        {
            for (var round = 1; round <= 2; round++)
            {
                File.Delete(count);
                using var game = Process.Start(new ProcessStartInfo(program, $"livre \"{count}\" 5") { UseShellExecute = false })!;
                try
                {
                    await UntilAsync(() => services.Guard.Activity?.ProcessId == game.Id, 40);
                    Expect(services.Guard.Activity?.ProcessId == game.Id, "O jogo de teste não foi reconhecido.");
                    await UntilAsync(() => services.Performance.Latest?.Frames.Current is not null, 40);
                    await Task.Delay(3000);
                    var (before, start) = await CountAsync(count);
                    await Task.Delay(1500);
                    var shown = services.Performance.Latest!;
                    var (after, end) = await CountAsync(count);
                    var real = (after - before) / ((end - start) / (double)Stopwatch.Frequency);
                    _measures[$"fps_jogo_{round}"] = $"{shown.Frames.Current:0.0} medidos, {real:0.0} contados pelo jogo";
                    Expect(shown.Frames.Current is { } fps && fps > real * 0.8 && fps < real * 1.2 && shown.DesktopFps is null, $"FPS do jogo: {_measures[$"fps_jogo_{round}"]}.");
                    await Task.Delay(300);
                    Expect(PanelModel.FpsDetail == services.Guard.Activity?.Name && PanelModel.Fps != "—", $"O painel não mostrou o jogo: {PanelModel.FpsDetail}, {PanelModel.Fps}.");
                    CapturePanel("painel-16-jogo");

                    // Minimizado, continua sendo o jogo; restaurado, o número segue o dele.
                    game.Refresh();
                    ShowWindow(game.MainWindowHandle, 6);
                    await Task.Delay(3000);
                    Expect(services.Performance.Latest is { Activity: not null, DesktopFps: null }, "Minimizar o jogo trocou para o FPS do desktop.");
                    ShowWindow(game.MainWindowHandle, 9);
                    await Task.Delay(3000);
                    Expect(services.Performance.Latest is { DesktopFps: null, Frames.Current: not null }, "Restaurado, o jogo ficou sem FPS.");
                    Expect(Meters() == 1, $"Com o jogo, há {Meters()} medidores abertos.");
                }
                finally
                {
                    game.Kill(); // Aberto por este autoteste.
                    await game.WaitForExitAsync();
                }

                var clock = Stopwatch.StartNew();
                await UntilAsync(() => services.Performance.Latest is { Activity: null, DesktopFps: not null }, 60);
                _measures[$"volta_ao_desktop_{round}_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
                Expect(services.Performance.Latest is { Activity: null, DesktopFps: not null }, "Fechado o jogo, o FPS do desktop não voltou.");
                await Task.Delay(500);
                Expect(PanelModel.FpsDetail == "Desktop", $"Fechado o jogo, o painel ficou com {PanelModel.FpsDetail}.");
                Expect(Meters() == 1, $"No desktop, há {Meters()} medidores abertos.");
            }
        }
        finally
        {
            services.Performance.Updated -= Watch;
            services.Guard.Added = added;
        }

        Expect(mixed == 0, $"Em {mixed} leituras, o FPS do jogo e o do desktop apareceram juntos.");

        // O custo da novidade: o medidor e o T9Boost, com o painel aberto no desktop.
        using (var meter = Process.GetProcessesByName("PresentMon").First())
        {
            var used = meter.TotalProcessorTime;
            var own = await CpuAsync(TimeSpan.FromSeconds(12));
            meter.Refresh();
            _measures["cpu_medidor_desktop_percentual"] = Math.Round(100 * (meter.TotalProcessorTime - used).TotalSeconds / 12 / Environment.ProcessorCount, 2);
            _measures["cpu_t9boost_com_fps_do_desktop_percentual"] = own;
            _measures["memoria_medidor_desktop_mb"] = Math.Round(meter.PrivateMemorySize64 / 1048576.0, 1);
        }

        services.Overlay.Close();
        await UntilAsync(() => Meters() == 0, 12);
        Expect(Meters() == 0, "Fechar o painel deixou o medidor aberto.");
        _measures["cpu_t9boost_sem_painel_percentual"] = await CpuAsync(TimeSpan.FromSeconds(8));
        services.Overlay.Open();
        await Task.Delay(1000);

        static int Meters()
        {
            var all = Process.GetProcessesByName("PresentMon");
            foreach (var one in all) one.Dispose();
            return all.Length;
        }

        async Task<List<double>> MoveWindowAsync(TimeSpan time)
        {
            var window = new System.Windows.Interop.WindowInteropHelper(app.Window!).Handle;
            WindowInterop.GetWindowRect(window, out var r);
            var (clock, values) = (Stopwatch.StartNew(), new List<double>());
            for (var i = 0; clock.Elapsed < time; i++)
            {
                WindowInterop.SetWindowPos(window, 0, r.Left + i % 60, r.Top, 0, 0, WindowInterop.KeepSize | WindowInterop.KeepOrder | WindowInterop.WithoutActivating);
                await Task.Delay(8);
                if (i % 60 == 59 && services.Performance.Latest?.DesktopFps is { } fps) values.Add(Math.Round(fps));
            }

            WindowInterop.SetWindowPos(window, 0, r.Left, r.Top, 0, 0, WindowInterop.KeepSize | WindowInterop.KeepOrder | WindowInterop.WithoutActivating);
            return values.Count > 0 ? values : [0];
        }

        static async Task<(long Frames, long Ticks)> CountAsync(string file)
        {
            for (var i = 0; ; i++)
                try
                {
                    var parts = (await File.ReadAllTextAsync(file)).Split(' ');
                    return (long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
                }
                catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(20); // O arquivo estava sendo trocado.
                }
        }
    }

    /// <summary>Clique de verdade em "autorizar": abre o processo administrativo, que responde pronto para medir.</summary>
    private async Task AuthorizeAsync()
    {
        var focused = GetForegroundWindow();
        for (var i = 0; i < 5 && services.FrameSession.State == FrameSessionState.Off; i++)
        {
            PanelModel.Show(services.Performance.Latest! with { Access = FpsAccess.NeedsPermission });
            Panel.UpdateLayout();
            var button = (FrameworkElement)Panel.FindName("Authorize");
            var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            SetCursorPos((int)center.X, (int)center.Y);
            await Task.Delay(60);
            mouse_event(0x0002, 0, 0, 0, 0);
            mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(300);
        }

        for (var i = 0; i < 150 && services.FrameSession.State != FrameSessionState.Running; i++) await Task.Delay(100);
        Expect(services.FrameSession.State == FrameSessionState.Running, $"O clique em autorizar não abriu a medição: {services.FrameSession.State}.");
        Expect(GetForegroundWindow() == focused, "Autorizar tirou o foco da janela ativa.");
        services.FrameSession.Stop();
        for (var i = 0; i < 100 && services.FrameSession.State != FrameSessionState.Off; i++) await Task.Delay(100);
        Expect(services.FrameSession.State == FrameSessionState.Off, "A medição administrativa não terminou.");
        await services.Elevated.RunAsync(ElevatedOperation.RevokeFrameCapture, [], simulate: false, null, default);
    }

    /// <summary>Do clique no painel até desfazer no T9Recovery, com o driver de verdade. Só em máquina descartável.</summary>
    private async Task CpuTemperatureAsync()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        PanelModel.Show(services.Performance.Latest!);
        Panel.UpdateLayout();
        Expect(PanelModel.NeedsCpuSensor && Panel.FindName("ActivateCpu") is FrameworkElement { IsVisible: true }, "O painel não ofereceu a temperatura do processador.");
        Expect(Panel.ActualHeight is > 40 and < 52, $"Oferecer a temperatura mudou o tamanho do painel: {Panel.ActualHeight:0}.");
        CapturePanel("painel-10-ver-temperatura");
        PanelModel.ActivateCpuCommand.Execute(null);
        await Task.Delay(600);
        Expect(app.Model.Dialog is not null, "O painel não abriu a explicação do leitor de temperatura.");
        Capture("painel-11-instalar-leitor");
        app.Model.AnswerCommand.Execute("false");
        await Task.Delay(300);
        Expect(CpuDriverInstaller.Status == CpuDriverStatus.Missing && services.Changes.Active().Count == 0, "Recusar a instalação do leitor alterou algo.");
        Expect(!SensorTask.Exists, "Uma permissão permanente existia sem pedido.");
        PanelModel.ActivateCpuCommand.Execute(null);
        await Task.Delay(400);
        app.Model.AnswerCommand.Execute("true");
        for (var i = 0; i < 700 && services.CpuSensor.State is CpuSensorState.Off or CpuSensorState.Starting; i++) await Task.Delay(100);
        await Task.Delay(1500);
        _measures["temperatura_cpu"] = $"{services.CpuSensor.State} {services.CpuSensor.Current?.Temperature:0} {services.CpuSensor.Error}";
        Expect(CpuDriverInstaller.IsOurs, $"O leitor não foi instalado: {services.CpuSensor.Error}");
        Expect(services.Settings.Current.Overlay.ReadCpuTemperature == (services.CpuSensor.State == CpuSensorState.Running), "A preferência não corresponde ao resultado da leitura.");
        Expect(SensorTask.Exists == services.Changes.Active().Any(c => c.Kind == Core.Recovery.ChangeKind.SensorTask), "O T9Recovery não corresponde à permissão permanente.");
        app.Model.Navigate("Settings");
        await Task.Delay(400);
        Scroll(app.Window!, 420);
        await Task.Delay(300);
        Capture("painel-12-leitor-instalado");
        // A máquina virtual não informa a temperatura: aqui só se confere se a linha comporta os três botões.
        if (app.Model.Page is SettingsViewModel { Overlay: { } overlay })
        {
            (overlay.SensorNote, overlay.SensorAction, overlay.PromptAction) = ("Ativa. O Windows pede a sua autorização toda vez que o T9Boost abre.", "Desativar", "Abrir sem avisos");
            await Task.Delay(200);
            Capture("painel-14-abrir-sem-avisos");
        }

        app.Model.Navigate("Recovery");
        await Task.Delay(500);
        Capture("painel-13-recovery-leitor");
        var recovery = (RecoveryViewModel)app.Model.Page;
        var row = recovery.Changes.FirstOrDefault(c => c.Change.Kind == Core.Recovery.ChangeKind.Driver);
        Expect(row is not null, "O T9Recovery não mostra o driver instalado.");
        if (row is null) return;
        var removing = recovery.RevertCommand.ExecuteAsync(row);
        await Task.Delay(400);
        app.Model.AnswerCommand.Execute("true");
        await removing;
        Expect(CpuDriverInstaller.Status == CpuDriverStatus.Missing && services.Changes.Active().All(c => c.Kind != Core.Recovery.ChangeKind.Driver), "Desfazer no T9Recovery não removeu o driver.");
        app.Model.Navigate("Home");
        await Task.Delay(300);
    }

    private async Task LifecycleAsync()
    {
        app.Model.Navigate("Home");
        // As primeiras aberturas carregam recursos que ficam em cache; o vazamento aparece nas seguintes.
        await CycleOverlayAsync(10);
        var (memory, objects) = (Settled(), GetGuiResources(Process.GetCurrentProcess().Handle, 1) + GetGuiResources(Process.GetCurrentProcess().Handle, 0));
        await CycleOverlayAsync(30);
        var grown = Settled() - memory;
        var added = (int)(GetGuiResources(Process.GetCurrentProcess().Handle, 1) + GetGuiResources(Process.GetCurrentProcess().Handle, 0)) - (int)objects;
        (_measures["painel_30_aberturas_kb"], _measures["painel_30_aberturas_objetos"]) = (grown / 1024, added);
        Expect(grown < 3 * 1024 * 1024 && added < 30, $"Abrir e fechar 30 vezes deixou {grown / 1024} KB e {added} objetos do Windows.");

        services.Overlay.Open();
        app.Window!.Close();
        await Task.Delay(3000);
        _measures["memoria_painel_mb"] = PrivateMegabytes();
        var cpu = await CpuAsync(TimeSpan.FromSeconds(15));
        _measures["cpu_painel_percentual"] = cpu;
        Expect(cpu < 1.5, $"O painel usou {cpu}% de CPU.");
        Expect(services.Overlay.IsOpen, "Fechar a janela principal fechou o painel.");
        services.Overlay.Close();
        // Fechado ontem, o painel volta quando o Windows abre o T9Boost; ao abrir pelo atalho, continua como o usuário deixou.
        services.Overlay.Restore(startedByWindows: false);
        Expect(!services.Overlay.IsOpen, "O painel fechado voltou sem o Windows ter iniciado o T9Boost.");
        Configure(o => o with { OpenWithWindows = false });
        services.Overlay.Restore(startedByWindows: true);
        Expect(!services.Overlay.IsOpen, "O painel abriu com o Windows mesmo com a opção desligada.");
        Configure(o => o with { OpenWithWindows = true });
        services.Overlay.Restore(startedByWindows: true);
        Expect(services.Overlay.IsOpen && Panel.IsVisible, "O painel fechado não voltou ao iniciar com o Windows.");
        services.Overlay.Close();
        app.ShowWindow();
        await Task.Delay(1000);

        static long Settled()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return GC.GetTotalMemory(forceFullCollection: true);
        }
    }

    private async Task CycleOverlayAsync(int times)
    {
        for (var i = 0; i < times; i++)
        {
            services.Overlay.Open();
            await Task.Delay(60);
            services.Overlay.Close();
            await Task.Delay(40);
        }

        await Task.Delay(300);
    }

    private static void Scroll(DependencyObject root, double offset)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer { ScrollableHeight: > 100, IsVisible: true } viewer) viewer.ScrollToVerticalOffset(offset);
            else Scroll(child, offset);
        }
    }

    /// <summary>Sobre um fundo claro e outro escuro, para conferir a leitura com a transparência.</summary>
    private void CapturePanel(string name)
    {
        Panel.UpdateLayout();
        var content = (FrameworkElement)Panel.Content;
        double w = content.ActualWidth, h = content.ActualHeight;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 4), 192, 192, PixelFormats.Pbgra32);
        var scene = new DrawingVisual();
        using (var dc = scene.RenderOpen())
        {
            var picture = new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x2A, 0x24)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xD8, 0xC9, 0xA6)), null, new Rect(0, h, w, h));
            dc.DrawRectangle(picture, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(picture, null, new Rect(0, h, w, h));
        }

        bitmap.Render(scene);
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".jpg"));
        encoder.Save(file);
    }

    private static void PressHotkey()
    {
        foreach (var key in new byte[] { 0x11, 0x10, 0x79 }) keybd_event(key, 0, 0, 0);
        foreach (var key in new byte[] { 0x79, 0x10, 0x11 }) keybd_event(key, 0, 2, 0);
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, uint x, uint y, uint data, nint extra);

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nint extra);

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(nint process, uint kind);
}
