using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.App.Widgets;
using T9Boost.Core.Widgets;
using T9Boost.Windows.Desktop;

namespace T9Boost.App;

/// <summary>
/// Widgets na área de trabalho de verdade, com mouse e teclado reais e um programa do Windows por cima. As leituras são as do computador
/// de teste; só a imagem da previsão do tempo usa um exemplo, que nunca passa pelo serviço.
/// </summary>
internal sealed partial class SelfTest
{
    private WidgetController Desk => services.Widgets;
    private WidgetWindow Widget(WidgetKind kind) => Desk.Windows.TryGetValue(kind, out var window) ? window : throw new InvalidOperationException($"O widget {kind} não está aberto.");

    private async Task WidgetsAsync()
    {
        var wallpaper = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper\Windows\img0.jpg");
        if (Environment.GetEnvironmentVariable("CI") == "true" && File.Exists(wallpaper)) SystemParametersInfo(20, 0, wallpaper, 3);
        // A janela de trabalho da máquina de testes cobriria os widgets e receberia os cliques no lugar deles.
        if (Environment.GetEnvironmentVariable("CI") == "true")
            foreach (var type in new[] { "CASCADIA_HOSTING_WINDOW_CLASS", "ConsoleWindowClass" })
                if (FindWindow(type, null) is not 0 and var console) ShowWindow(console, 6);
        CloseMachineNotice();
        Expect(Desk.Start() is null, "Os widgets avisaram de uma falha que não houve.");
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        await IdleAsync(page);
        page.SetTabCommand.Execute("Widgets");
        await Task.Delay(500);
        Expect(!Desk.IsOpen && !Desk.Options.Enabled, "Os widgets não começam desligados.");
        page.Widgets.ToggleCommand.Execute(null);
        await Task.Delay(2500);
        page.OpenWidget(WidgetKind.Weather);
        await Task.Delay(500);
        Capture("widgets-1-pagina");
        foreach (var (offset, name) in new[] { (700.0, "widgets-2-personalizar"), (1500.0, "widgets-3-personalizar") })
        {
            Scroll(app.Window!, offset);
            await Task.Delay(300);
            Capture(name);
        }

        app.Window!.Close();
        await Task.Delay(3000);
        CheckDefaults();
        CaptureScreen("widgets-4-area-de-trabalho");
        (_measures["memoria_widgets_mb"], var cpu) = (PrivateMegabytes(), await CpuAsync(TimeSpan.FromSeconds(15)));
        _measures["cpu_widgets_percentual"] = cpu;
        Expect(cpu < 1.5, $"Os widgets usaram {cpu}% de CPU.");
        Desk.Save(d => d with { LowPower = true });
        await Task.Delay(500);
        _measures["cpu_widgets_baixo_consumo_percentual"] = await CpuAsync(TimeSpan.FromSeconds(15));
        Desk.Save(d => d with { LowPower = false });

        await WidgetInputAsync();
        await WidgetMagnetAsync();
        await WidgetLooksAsync();
        await WidgetLayersAsync();
        await WidgetCyclesAsync();
        await WidgetExplorerAsync();
        Desk.SetEnabled(false);
        await Task.Delay(500);
        Expect(!Desk.IsOpen && Desk.Glass.IsEmpty, "Desligar os widgets deixou janelas ou imagens.");
        Desk.Save(_ => new());
        await LocationAsync();
        app.ShowWindow();
        await Task.Delay(1000);
    }

    /// <summary>
    /// A conversa de verdade com a localização do Windows. Na máquina de testes, descartável, o pedido de permissão recebe um Sim; se não houver
    /// posição, nada pode mudar. A interface não pode travar enquanto isso.
    /// </summary>
    private async Task LocationAsync()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var search = services.City.FindAsync();
        var last = clock.Elapsed;
        var slowest = TimeSpan.Zero;
        var asked = false;
        while (!search.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(90))
        {
            if (!asked && clock.Elapsed > TimeSpan.FromSeconds(6))
            {
                asked = true;
                CaptureScreen("widgets-9-localizacao");
                if (Environment.GetEnvironmentVariable("CI") == "true")
                {
                    foreach (var key in new byte[] { 0x25, 0x0D }) // O foco começa no Não: seta para a esquerda e Enter.
                    {
                        keybd_event(key, 0, 0, 0);
                        keybd_event(key, 0, 2, 0);
                        await Task.Delay(300);
                    }
                }
            }

            await Task.Delay(50);
            if (clock.Elapsed - last > slowest) slowest = clock.Elapsed - last;
            last = clock.Elapsed;
        }

        _measures["localizacao_do_windows"] = $"{services.City.State} em {clock.ElapsedMilliseconds} ms{(asked ? ", com o pedido do Windows" : "")}, cidade {Desk.Options.City?.Name ?? "nenhuma"}, interface parada por até {slowest.TotalMilliseconds:0} ms";
        Expect(search.IsCompleted, "O Windows não respondeu sobre a localização.");
        Expect(slowest < TimeSpan.FromSeconds(3), $"Perguntar a localização travou a interface por {slowest.TotalMilliseconds:0} ms.");
        Expect(services.City.State is CitySearch.Found == Desk.Options.City is not null, $"Com a localização em {services.City.State}, a cidade ficou {(Desk.Options.City is null ? "vazia" : "preenchida")}.");
        CaptureScreen("widgets-9-localizacao-depois");
        Desk.Save(_ => new());
        services.City.Show(CitySearch.Idle);
    }

    /// <summary>Aviso do Windows da máquina de testes sobre o arquivo de paginação, que abre no meio da tela e recebe os cliques no lugar dos widgets.</summary>
    private static void CloseMachineNotice()
    {
        if (Environment.GetEnvironmentVariable("CI") == "true" && FindWindow("#32770", "System Properties") is not 0 and var notice) PostNotice(notice, 0x0010, 0, 0);
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostNotice(nint window, uint message, nint w, nint l);

    private void CheckDefaults()
    {
        var wanted = Enum.GetValues<WidgetKind>().Where(k => Desk.Options.Of(k).Enabled).ToList();
        Expect(wanted.Count > 0 && Desk.Windows.Keys.Order().SequenceEqual(wanted.Order()), $"Widgets abertos: {string.Join(", ", Desk.Windows.Keys)}.");
        Expect(Desk.Options.Arranged, "Os widgets não foram distribuídos na primeira vez.");
        var screen = Screens.All().First(s => s.IsPrimary);
        var windows = Desk.Windows.Values.ToList();
        foreach (var window in windows)
        {
            var b = window.Bounds;
            Expect(window.IsVisible && b.Left >= screen.Left && b.Top >= screen.Top && b.Right <= screen.Right && b.Bottom <= screen.Bottom, $"{window.Kind} fora da tela: {b.Left},{b.Top} {b.Width}x{b.Height}.");
            Expect((window.NativeStyle & 0x8) == 0 && (window.NativeStyle & 0x80) != 0 && ((window.NativeStyle & 0x08000000) != 0) == (window.Kind != WidgetKind.Notes), $"{window.Kind} com estilo de janela inesperado: {window.NativeStyle:X}.");
            Expect(window.HasGlass == Desk.Options.Of(window.Kind).Glass, $"{window.Kind} sem o fundo pedido.");
            foreach (var other in windows.Where(o => o.Kind > window.Kind).Select(o => (o.Kind, Area: o.Bounds)))
                Expect(b.Right <= other.Area.Left || other.Area.Right <= b.Left || b.Bottom <= other.Area.Top || other.Area.Bottom <= b.Top, $"{window.Kind} sobrepõe {other.Kind}.");
        }

        Expect(Desk.Feed.Performance is not null, "Os widgets não receberam as leituras do monitoramento.");
    }

    /// <summary>Arrastar, bloquear, redimensionar e escrever com o mouse e o teclado.</summary>
    private async Task WidgetInputAsync()
    {
        foreach (var kind in new[] { WidgetKind.Clock, WidgetKind.Notes }) Desk.Save(kind, w => w with { Enabled = true, Locked = false });
        await Task.Delay(1500);
        var clock = Widget(WidgetKind.Clock);
        var before = clock.Bounds;
        await DragAsync(before.Left + (before.Width / 2), before.Top + (before.Height / 2), 0, 70);
        var after = clock.Bounds;
        Expect((after.Left - before.Left, after.Top - before.Top) == (0, 70), $"Arrastar moveu {after.Left - before.Left},{after.Top - before.Top}.");
        var saved = WidgetPlacement.Resolve(Desk.Options.Of(WidgetKind.Clock), Screens.All().First(s => s.IsPrimary), after.Width, after.Height);
        Expect(Math.Abs(saved.X - after.Left) <= 1 && Math.Abs(saved.Y - after.Top) <= 1, "O lugar do widget não foi guardado.");

        Desk.Save(WidgetKind.Clock, w => w with { Locked = true });
        await Task.Delay(300);
        await DragAsync(after.Left + (after.Width / 2), after.Top + (after.Height / 2), 0, -50);
        Expect(clock.Bounds.Top == after.Top, "Um widget bloqueado saiu do lugar.");
        Desk.Save(WidgetKind.Clock, w => w with { Locked = false });
        await Task.Delay(300);
        await DragAsync(after.Right - 7, after.Bottom - 7, 50, 50);
        Expect(Desk.Options.Of(WidgetKind.Clock).Scale > 110 && clock.Bounds.Width > after.Width + 20, $"O canto não redimensionou: {Desk.Options.Of(WidgetKind.Clock).Scale}% {clock.Bounds.Width} de {after.Width}.");
        Expect(Math.Abs(clock.Bounds.Left - after.Left) <= 1 && Math.Abs(clock.Bounds.Top - after.Top) <= 1, "Redimensionar tirou o widget do lugar.");

        var notes = Widget(WidgetKind.Notes);
        var area = notes.Bounds;
        SetCursorPos(area.Left + (area.Width / 2), area.Top + (area.Height / 2));
        await Task.Delay(80);
        mouse_event(0x0002, 0, 0, 0, 0);
        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(400);
        foreach (var key in new byte[] { 0x54, 0x39 })
        {
            keybd_event(key, 0, 0, 0);
            keybd_event(key, 0, 2, 0);
        }

        await Task.Delay(1500);
        Expect(Desk.Notes.Read().Equals("t9", StringComparison.OrdinalIgnoreCase), $"A anotação digitada não foi guardada: \"{Desk.Notes.Read()}\".");
        SetCursorPos(5, 5);
    }

    private static async Task DragAsync(int x, int y, int right, int down)
    {
        SetCursorPos(x, y);
        await Task.Delay(150);
        mouse_event(0x0002, 0, 0, 0, 0);
        for (var i = 1; i <= 10; i++)
        {
            await Task.Delay(25);
            SetCursorPos(x + (right * i / 10), y + (down * i / 10));
        }

        await Task.Delay(80);
        mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(500);
    }

    /// <summary>Todos ligados, com a aparência mudada e devolvida.</summary>
    private async Task WidgetLooksAsync()
    {
        Desk.Save(d => Enum.GetValues<WidgetKind>().Aggregate(d, (now, k) => now.With(k, w => w with { Enabled = true })));
        await Task.Delay(1500);
        Desk.Arrange();
        await Task.Delay(3500);
        Expect(Desk.Windows.Count == Enum.GetValues<WidgetKind>().Length, "Nem todos os widgets abriram.");
        Expect(Desk.Feed.Volumes.Count > 0, "O widget de armazenamento não leu os discos.");
        CaptureScreen("widgets-5-todos");
        Desk.Save(WidgetKind.Calendar, w => w with { Glass = false, Border = 0, Color = "#FFC53D", Accent = "#FF6262", Opacity = 60, TextSize = 130, Font = "Georgia" });
        await Task.Delay(500);
        var calendar = Widget(WidgetKind.Calendar);
        Expect(!calendar.HasGlass, "Desligar o fundo Glass não teve efeito.");
        Expect(calendar.Content is FrameworkElement { Opacity: > 0.59 and < 0.61 }, "A opacidade do widget não foi aplicada.");
        CaptureScreen("widgets-6-personalizado");
        Desk.Save(WidgetKind.Calendar, w => DesktopSettings.Default(WidgetKind.Calendar) with { Enabled = true, X = w.X, Y = w.Y, Monitor = w.Monitor });
        var today = DateOnly.FromDateTime(DateTime.Now);
        var sample = new WidgetFeed
        {
            City = new("Exemplo do autoteste", "", 0, 0),
            Weather = new(DateTime.UtcNow, 24, 25, 61, 9, 2, true, [new(today, 2, 28, 18, 10), new(today.AddDays(1), 61, 24, 17, 80), new(today.AddDays(2), 0, 30, 18, 0), new(today.AddDays(3), 95, 26, 19, 90)], []),
            Media = new("Música do autoteste", "Artista", true, true, true, true, null), Network = (42_300_000, 5_100_000), HasNetwork = true,
        };
        WidgetKind[] shown = [WidgetKind.Weather, WidgetKind.Media, WidgetKind.Network];
        var weather = Widget(WidgetKind.Weather);
        var before = weather.Bounds;
        Desk.IsFrozen = true;
        await Task.Delay(700); // Uma leitura que já estava a caminho.
        foreach (var kind in shown) Widget(kind).Update(sample);
        await Task.Delay(900);
        foreach (var other in Desk.Windows.Values.Where(w => w != weather).Select(w => (w.Kind, Area: w.Bounds)))
            Expect(weather.Bounds.Right <= other.Area.Left || other.Area.Right <= weather.Bounds.Left || weather.Bounds.Bottom <= other.Area.Top || other.Area.Bottom <= weather.Bounds.Top, $"Com a previsão, o widget do tempo cobriu {other.Kind}.");
        CaptureScreen("widgets-7-exemplos");
        Desk.IsFrozen = false;
        foreach (var kind in shown) Widget(kind).Update(Desk.Feed);
        await Task.Delay(400);
        var now = weather.Bounds;
        Expect((now.Left, now.Top, now.Width, now.Height) == (before.Left, before.Top, before.Width, before.Height), $"Depois de mudar de tamanho, o widget ficou em {now.Left},{now.Top}, e não em {before.Left},{before.Top}.");
    }

    /// <summary>Atrás dos programas, à vista com "Mostrar área de trabalho", parados quando cobertos e fechados durante um jogo.</summary>
    private async Task WidgetLayersAsync()
    {
        using var program = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Maximized })!;
        try
        {
            for (var i = 0; i < 50 && program.MainWindowHandle == 0; i++)
            {
                await Task.Delay(200);
                program.Refresh();
            }

            var front = program.MainWindowHandle;
            Expect(front != 0, "O programa de apoio não abriu.");
            WindowInterop.SetForegroundWindow(front);
            await Task.Delay(3000);
            Expect(Desk.Windows.Values.All(w => IsAbove(front, w.Handle)), "Um widget ficou na frente de um programa.");
            Expect(Desk.Visible.Count == 0, $"Widgets cobertos continuaram sendo atualizados: {string.Join(", ", Desk.Visible)}.");
            _measures["cpu_widgets_cobertos_percentual"] = await CpuAsync(TimeSpan.FromSeconds(8));

            await ShowDesktopAsync();
            Expect(Desk.Windows.Values.All(w => !DesktopProbe.IsDesktopAbove(w.Handle)) && Desk.Visible.Count > 0, "\"Mostrar área de trabalho\" escondeu os widgets.");
            CaptureScreen("widgets-8-mostrar-area-de-trabalho");
            // O foco na barra de tarefas não muda o que está à vista.
            WindowInterop.SetForegroundWindow(FindWindow("Shell_TrayWnd", null));
            await Task.Delay(2000);
            Expect(Desk.Windows.Values.All(w => !DesktopProbe.IsDesktopAbove(w.Handle)) && Desk.Visible.Count > 0, "Os widgets sumiram com o foco na barra de tarefas.");
            await ShowDesktopAsync();
            for (var i = 0; i < 4; i++)
            {
                await ShowDesktopAsync();
                Expect(Desk.Windows.Values.All(w => !DesktopProbe.IsDesktopAbove(w.Handle)) && Desk.Visible.Count > 0, $"\"Mostrar área de trabalho\" escondeu os widgets na repetição {i + 1}.");
                await ShowDesktopAsync();
            }

            WindowInterop.SetForegroundWindow(front);
            await Task.Delay(1500);
            Expect(Desk.Windows.Values.All(w => !w.IsRaised && IsAbove(front, w.Handle)), "Os widgets não voltaram para trás do programa.");

            var file = program.MainModule!.FileName;
            var (added, clock) = (services.Guard.Added, Stopwatch.StartNew());
            services.Guard.Added = () => [file];
            while (Desk.IsOpen && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(300);
            Expect(!Desk.IsOpen && Desk.IsHeldByGame && Desk.Options.Enabled, "Os widgets não fecharam ao abrir um jogo.");
            services.Guard.Added = added;
            clock.Restart();
            program.Kill();
            while (!Desk.IsOpen && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(300);
            Expect(Desk.IsOpen, "Os widgets não voltaram depois do jogo.");
        }
        finally
        {
            if (!program.HasExited) program.Kill();
        }
    }

    private async Task WidgetCyclesAsync()
    {
        await SwitchAsync(8);
        var (memory, objects) = (Used(), GetGuiResources(Process.GetCurrentProcess().Handle, 0) + GetGuiResources(Process.GetCurrentProcess().Handle, 1));
        await SwitchAsync(20);
        var (grown, added) = (Used() - memory, (int)(GetGuiResources(Process.GetCurrentProcess().Handle, 0) + GetGuiResources(Process.GetCurrentProcess().Handle, 1)) - (int)objects);
        (_measures["widgets_20_ciclos_kb"], _measures["widgets_20_ciclos_objetos"]) = (grown / 1024, added);
        Expect(grown < 4 * 1024 * 1024 && added < 40, $"Ligar e desligar os widgets 20 vezes deixou {grown / 1024} KB e {added} objetos do Windows.");

        async Task SwitchAsync(int times)
        {
            for (var i = 0; i < times; i++)
            {
                Desk.SetEnabled(false);
                await Task.Delay(120);
                Desk.SetEnabled(true);
                await Task.Delay(250);
            }

            await Task.Delay(500);
        }

        static long Used()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return GC.GetTotalMemory(forceFullCollection: true);
        }
    }

    /// <summary>Os widgets não dependem do Explorador: se ele reiniciar, continuam na área de trabalho.</summary>
    private async Task WidgetExplorerAsync()
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        foreach (var explorer in Process.GetProcessesByName("explorer")) explorer.Kill();
        for (var i = 0; i < 60 && Process.GetProcessesByName("explorer").Length == 0; i++) await Task.Delay(250);
        if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe").Dispose();
        var clock = Stopwatch.StartNew();
        await Task.Delay(6000);
        while (Desk.Windows.Values.Any(w => DesktopProbe.IsDesktopAbove(w.Handle)) && clock.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(300);
        Expect(Desk.IsOpen && Desk.Windows.Values.All(w => w.IsVisible && !DesktopProbe.IsDesktopAbove(w.Handle)), "Os widgets sumiram quando o Explorador reiniciou.");
    }

    private static async Task ShowDesktopAsync()
    {
        foreach (var key in new byte[] { 0x5B, 0x44 }) keybd_event(key, 0, 0, 0);
        foreach (var key in new byte[] { 0x44, 0x5B }) keybd_event(key, 0, 2, 0);
        await Task.Delay(2500);
    }

    private static bool IsAbove(nint first, nint second)
    {
        for (var window = GetWindow(first, 2); window != 0; window = GetWindow(window, 2))
            if (window == second) return true;
        return false;
    }

    /// <summary>A tela inteira, como o usuário a vê.</summary>
    private void CaptureScreen(string name, bool pointer = false)
    {
        var screen = Screens.BoundsOf(Screens.All().First(s => s.IsPrimary).Id);
        int width = screen.Right - screen.Left, height = screen.Bottom - screen.Top;
        if (width <= 0) return;
        var source = GetDC(0);
        var memory = CreateCompatibleDC(source);
        var bitmap = CreateCompatibleBitmap(source, width, height);
        var previous = SelectObject(memory, bitmap);
        try
        {
            BitBlt(memory, 0, 0, width, height, source, screen.Left, screen.Top, 0x40CC0020);
            var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            if (pointer && GetCursorInfo(ref cursor)) DrawIconEx(memory, cursor.X - screen.Left, cursor.Y - screen.Top, cursor.Cursor, 0, 0, 0, 0, 3);
            SelectObject(memory, previous);
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())));
            using var file = File.Create(Path.Combine(output, name + ".jpg"));
            encoder.Save(file);
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(0, source);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SystemParametersInfo(uint action, uint parameter, string value, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorInfo(ref CursorInfo info);

    [LibraryImport("user32.dll")]
    private static partial int DrawIconEx(nint context, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string type, string? title);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint context, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int BitBlt(nint target, int x, int y, int width, int height, nint source, int left, int top, uint operation);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint context);
}
