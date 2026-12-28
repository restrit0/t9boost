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
        Expect(PanelModel is { Fps: "—", FpsDetail: "sem jogo" }, "O painel mostrou FPS sem nenhum jogo aberto.");
        Expect(PanelModel.Memory.EndsWith('%') && PanelModel.Cpu.EndsWith('%'), "O painel não recebeu as leituras do monitoramento.");
        _measures["painel_tamanho"] = $"{Panel.ActualWidth:0}x{Panel.ActualHeight:0}";
        Expect(Panel.ActualWidth is > 330 and < 370 && Panel.ActualHeight is > 95 and < 125, $"Tamanho inicial do painel fora do pedido: {Panel.ActualWidth:0}x{Panel.ActualHeight:0}");

        await PositionAsync();
        await InputAsync(focused);
        await PanelMagnetAsync();
        await AppearanceAsync();
        await PanelGlassAsync();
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
        Expect(Panel.ActualHeight < 70, "Minimizar não reduziu o painel.");
        PanelModel.ToggleExpandedCommand.Execute(null);
        await Task.Delay(300);
        Expect(!PanelModel.IsMinimized && Panel.ActualHeight > 70, "Mais detalhes não devolveu o painel inteiro.");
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
        Expect(Panel.ActualHeight is > 95 and < 125, $"Oferecer a temperatura mudou o tamanho do painel: {Panel.ActualHeight:0}.");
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
