using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using T9Boost.App.Services;
using T9Boost.App.StartMenu;
using T9Boost.App.ViewModels;
using T9Boost.Core.StartMenu;

namespace T9Boost.App;

/// <summary>
/// Os cinco menus com a tecla Windows, o mouse e o teclado de verdade: cada um abre no lugar do original, pesquisa, fecha e troca, e o
/// original volta a responder quando deve. As opções de energia nunca são acionadas aqui.
/// </summary>
internal sealed partial class SelfTest
{
    private const byte WinKey = 0x5B, EscapeKey = 0x1B, EnterKey = 0x0D;
    private StartMenuController Menu => services.StartMenu;

    private async Task StartMenuAsync()
    {
        app.Window!.WindowState = WindowState.Minimized;
        var console = FindWindow("ConsoleWindowClass", null); // A janela da própria execução cobriria as fotos.
        if (console != 0) _ = ShowWindow(console, 6);
        SetCursorPos(300, 200);
        await OriginalAsync("antes de escolher um menu");
        Menu.Start();
        var opening = new List<double>();
        foreach (var style in new[] { StartStyle.Glass, StartStyle.Columns, StartStyle.Panel, StartStyle.FullScreen, StartStyle.Games })
        {
            Menu.Choose(style);
            await UntilAsync(() => Menu is { IsListening: true, Window: not null } && Menu.Window.View.DataContext is StartMenuModel m && m.Style == style, 30);
            if (style == StartStyle.Glass) await UntilAsync(() => services.Settings.Current.StartMenu.Pins is not null, 60);
            Expect(Menu.IsListening && Menu.Window is not null, $"{style}: o menu não ficou pronto.");
            if (Menu.Window is null) continue;
            var model = (StartMenuModel)Menu.Window.View.DataContext;
            for (var i = 0; i < 3; i++)
            {
                await Task.Delay(500);
                var clock = Stopwatch.StartNew();
                Tap(WinKey);
                while (Menu.Window is not { IsOpen: true } && clock.ElapsedMilliseconds < 3000) await Task.Delay(1);
                opening.Add(clock.Elapsed.TotalMilliseconds);
                Expect(Menu.Window.IsOpen, $"{style}: a tecla Windows não abriu o menu.");
                await Task.Delay(900);
                Expect(Menu.Window.IsOpen && GetForegroundWindow() == Menu.Window.Handle, $"{style}: o menu não ficou na frente ({Front()}).");
                if (i == 2) break;
                Tap(WinKey);
                await Task.Delay(400);
                Expect(!Menu.Window.IsOpen && !IsOriginalInFront(), $"{style}: a tecla Windows não fechou o menu ({Front()}).");
            }

            await Task.Delay(1500);
            CaptureScreen($"{(int)style}-{style}");
            Expect(!StartMenuView.All<System.Windows.Controls.Button>(Menu.Window.View).Any(b => b.ToolTip is System.Windows.Controls.ToolTip { IsOpen: true }), $"{style}: o nome de um programa apareceu com o mouse parado.");
            Expect(style == StartStyle.Games ? model.Games.Count >= 4 : model.Pins.Count >= 6, $"{style}: {model.Pins.Count} fixados e {model.Games.Count} jogos.");
            Expect(model.Pins.Take(6).All(p => p.Icon is not null), $"{style}: há fixados sem imagem.");
            if (style is StartStyle.Glass or StartStyle.Columns or StartStyle.Panel) Expect(Menu.Window.HasBlur, $"{style}: sem o desfoque do Windows.");
            CheckPlace(style);

            for (var turn = 0; ; turn++)
            {
                foreach (var key in "NOTEP"u8) Tap(key);
                await Task.Delay(700);
                var (found, query, first) = (model.Selected is StartItem { Name: "Notepad" }, model.Query, model.Selected?.Name);
                if (found) CaptureScreen($"{(int)style}-{style}-pesquisa");
                Tap(EscapeKey);
                await Task.Delay(300);
                // Um programa da própria máquina pode abrir por cima, e o menu fecha, como deve. Só nesse caso o passo é refeito.
                _ = GetWindowThreadProcessId(GetForegroundWindow(), out var front);
                if (turn < 3 && !Menu.Window.IsOpen && front != Environment.ProcessId && !IsOriginalInFront())
                {
                    _measures[$"menu_{style}_interrompido_{turn + 1}"] = Front();
                    await Task.Delay(1500);
                    Tap(WinKey);
                    await Task.Delay(900);
                    continue;
                }

                Expect(found && query.Equals("notep", StringComparison.OrdinalIgnoreCase), $"{style}: digitei \"notep\", a pesquisa ficou \"{query}\" e o primeiro é {first}.");
                Expect(Menu.Window.IsOpen && model.IsHome, $"{style}: Esc não limpou a pesquisa ({Front()}).");
                break;
            }

            if (style is StartStyle.Glass)
            {
                model.ToggleAllCommand.Execute(null);
                await Task.Delay(900);
                CaptureScreen($"{(int)style}-{style}-todos");
                Tap(EscapeKey);
                await Task.Delay(300);
                // A máquina de testes nunca abriu um programa pelo Windows. Os quatro abaixo servem só para conferir o desenho.
                model.Suggestions = [.. Menu.Library.All.Where(a => !model.IsPinned(a)).Take(4)];
                await Task.Delay(700);
                CaptureScreen($"{(int)style}-{style}-sugestoes");
            }

            Tap(EscapeKey);
            await Task.Delay(400);
            Expect(!Menu.Window.IsOpen, $"{style}: Esc não fechou o menu.");
            await ClickStartAsync(style);
        }

        _measures["menu_abertura_ms"] = opening.Select(o => Math.Round(o)).ToArray();
        if (opening.Count == 0) return;
        opening.Sort();
        // Folga para a máquina de testes, sem placa de vídeo. O valor medido vai para o relatório.
        Expect(opening[opening.Count / 2] < 600, $"O menu demorou {opening[opening.Count / 2]:0} ms para abrir.");

        Step("menu Iniciar: abrir um programa");
        await LaunchAsync();
        Step("menu Iniciar: atalhos com a tecla Windows");
        await ShortcutsAsync();
        Step("menu Iniciar: jogo e falhas");
        await FallbacksAsync();
        Step("menu Iniciar: consumo");
        SetCursorPos(300, 200);
        await Task.Delay(3000);
        _measures["menu_cpu_escondido_percentual"] = await CpuAsync(TimeSpan.FromSeconds(10));
        _measures["menu_memoria_mb"] = PrivateMegabytes();
        Expect((double)_measures["menu_cpu_escondido_percentual"] < 1, $"Escondido, o menu usa {_measures["menu_cpu_escondido_percentual"]}% do processador.");

        Step("menu Iniciar: página");
        await PageAsync();
        Menu.Choose(StartStyle.Original);
        await UntilAsync(() => !Menu.IsListening, 10);
        Expect(!Menu.IsListening && Menu.Window is null, "Com o original escolhido, o T9Boost continuou observando a tecla.");
        await OriginalAsync("depois de restaurar");
    }

    /// <summary>Dentro da área visível, sem cobrir a barra de tarefas.</summary>
    private void CheckPlace(StartStyle style)
    {
        var screen = Screens.All().First(s => s.IsPrimary);
        WindowInterop.GetWindowRect(Menu.Window!.Handle, out var r);
        if (style != StartStyle.FullScreen)
        {
            Expect(r.Left >= screen.Left && r.Top >= screen.Top && r.Right <= screen.Right && r.Bottom <= screen.Bottom, $"{style}: fora da área visível ({r.Left},{r.Top},{r.Right},{r.Bottom}).");
            return;
        }

        var all = Screens.BoundsOf(screen.Id);
        Expect((r.Left, r.Top, r.Right, r.Bottom) == (all.Left, all.Top, all.Right, all.Bottom), $"Tela cheia não cobre o monitor ({r.Left},{r.Top},{r.Right},{r.Bottom}).");
        if (StartMenuController.Buttons() is [var button, ..]) Expect(WindowAt((button.Left + button.Right) / 2, (button.Top + button.Bottom) / 2) != Menu.Window.Handle, "Tela cheia escondeu a barra de tarefas.");
    }

    private async Task ClickStartAsync(StartStyle style)
    {
        var turns = 0;
        for (var open = true; ; open = false)
        {
            Expect(await HoverStartAsync(), "O botão Iniciar não foi encontrado parado na barra.");
            if (!open && Menu.Window is { IsOpen: false } && turns++ < 3)
            {
                // Um programa da própria máquina abriu por cima e o menu fechou, como deve: começa de novo pelo clique que abre.
                _measures[$"menu_{style}_clique_interrompido_{turns}"] = Front();
                open = true;
            }

            mouse_event(0x0002, 0, 0, 0, 0);
            mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(900);
            Expect(Menu.Window is { } window && window.IsOpen == open && !IsOriginalInFront(), $"{style}: o clique em Iniciar não {(open ? "abriu" : "fechou")} o menu ({Front()}).");
            if (!open) break;
        }

        SetCursorPos(300, 200);
        await Task.Delay(200);
    }

    /// <summary>Leva o mouse ao botão. Se um programa da máquina entrar na barra e empurrá-lo, vai de novo ao lugar certo.</summary>
    private static async Task<bool> HoverStartAsync()
    {
        for (var i = 0; i < 6; i++)
        {
            if (StartMenuController.Buttons() is not [var place, ..]) return false;
            SetCursorPos((place.Left + place.Right) / 2, (place.Top + place.Bottom) / 2);
            await Task.Delay(1500);
            if (StartMenuController.Buttons() is [var now, ..] && now == place) return true;
        }

        return false;
    }

    private async Task LaunchAsync()
    {
        var before = Process.GetProcessesByName("Notepad").Select(p => p.Id).ToHashSet();
        Tap(WinKey);
        await Task.Delay(900);
        foreach (var key in "NOTEPAD"u8) Tap(key);
        await Task.Delay(500);
        Tap(EnterKey);
        await UntilAsync(() => New().Any(p => p.MainWindowHandle != 0), 25);
        await Task.Delay(1500);
        var opened = New();
        Expect(opened.Count > 0, "Enter não abriu o Bloco de Notas.");
        Expect(Menu.Window is not { IsOpen: true }, "O menu continuou aberto depois de abrir um programa.");
        Expect(opened.Any(p => p.MainWindowHandle == GetForegroundWindow()), $"O programa aberto não ficou na frente ({Front()}).");
        foreach (var process in opened) process.Kill();
        await Task.Delay(800);

        List<Process> New() => [.. Process.GetProcessesByName("Notepad").Where(p => !before.Contains(p.Id))];
    }

    /// <summary>Win com outra tecla continua sendo do Windows, e a tecla nunca fica presa.</summary>
    private async Task ShortcutsAsync()
    {
        for (var i = 0; i < 2; i++) // Win+D mostra a área de trabalho e volta.
        {
            keybd_event(WinKey, 0, 0, 0);
            await Task.Delay(60);
            Tap(0x44);
            await Task.Delay(60);
            keybd_event(WinKey, 0, 2, 0);
            await Task.Delay(1500);
            Expect(Menu.Window is not { IsOpen: true } && !IsOriginalInFront(), $"Win+D abriu um menu ({Front()}).");
            if (i == 0) Expect(IsDesktopShown(), "Win+D não mostrou a área de trabalho.");
        }

        Tap(WinKey);
        await Task.Delay(700);
        Expect((GetAsyncKeyState(WinKey) & 0x8000) == 0 && (GetAsyncKeyState(0xA3) & 0x8000) == 0, "Uma tecla ficou presa depois de abrir o menu.");
        Tap(EscapeKey);
        await Task.Delay(400);

        static bool IsDesktopShown() => T9Boost.Windows.Desktop.DesktopProbe.IsDesktopShown([]);
    }

    private async Task FallbacksAsync()
    {
        var real = Menu.HasGame;
        Menu.HasGame = () => true;
        Menu.Follow();
        await UntilAsync(() => !Menu.IsListening, 5);
        Expect(Menu.IsHeldByGame && !Menu.IsListening, "Com um jogo aberto, o T9Boost continuou observando a tecla.");
        await OriginalAsync("durante um jogo");
        Menu.HasGame = real;
        Menu.Follow();
        await UntilAsync(() => Menu.IsListening, 5);
        Tap(WinKey);
        await Task.Delay(900);
        Expect(Menu.Window is { IsOpen: true }, "O menu não voltou depois do jogo.");
        Tap(WinKey);
        await Task.Delay(600);

        // Interface travada por 4 segundos, no meio do pedido.
        var opened = Task.Run(async () =>
        {
            await Task.Delay(300);
            Tap(WinKey);
            await Task.Delay(3000);
            return IsOriginalInFront();
        });
        await app.Dispatcher.InvokeAsync(() => Thread.Sleep(4000));
        Expect(await opened, "Com a interface travada, o menu original não abriu no lugar.");
        await Task.Delay(700);
        Expect(Menu.Window is not { IsOpen: true }, "O menu abriu atrasado por cima do original.");
        Tap(EscapeKey);
        await Task.Delay(800);
        Tap(WinKey);
        await Task.Delay(900);
        Expect(Menu.Window is { IsOpen: true }, "O menu não voltou a responder depois da falha.");
        Tap(EscapeKey);
        await Task.Delay(500);
    }

    private async Task PageAsync()
    {
        app.Window!.WindowState = WindowState.Normal;
        Resize(1360, 780);
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        page.Tab = "StartMenu";
        await UntilAsync(() => page.StartMenu.Cards.All(c => c.IsOriginal || c.Picture is not null), 60);
        Expect(page.StartMenu.Cards.All(c => c.IsOriginal || c.Picture is not null), "Há menus sem amostra na página.");
        await Task.Delay(500);
        Capture("pagina-menu");
        page.StartMenu.ChooseCommand.Execute(page.StartMenu.Cards[0]);
        await Task.Delay(500);
        Expect(services.Settings.Current.StartMenu.Style == StartStyle.Glass && page.StartMenu is { IsOn: true } && page.StartMenu.Cards[0].IsOn && page.IsAnyOn, "Um clique na página não trocou o menu.");
        page.StartMenu.ChooseCommand.Execute(page.StartMenu.Cards[^1]);
        await Task.Delay(300);
        Expect(!page.StartMenu.IsOn && page.StartMenu.Cards[^1].IsOn, "Um clique na página não devolveu o menu original.");
        app.Model.Navigate("Home");
        app.Window.WindowState = WindowState.Minimized;
    }

    private async Task OriginalAsync(string when)
    {
        Tap(WinKey);
        await UntilAsync(IsOriginalInFront, 6);
        Expect(IsOriginalInFront(), $"O menu original não abriu {when} ({Front()}).");
        await Task.Delay(500);
        Tap(EscapeKey);
        await Task.Delay(900);
    }

    private static void Tap(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    private static string Front()
    {
        var window = GetForegroundWindow();
        _ = GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return "nenhum programa";
        }
    }

    private static bool IsOriginalInFront() => Front() is "StartMenuExperienceHost" or "SearchHost" or "SearchApp";

    private static nint WindowAt(int x, int y) => WindowFromPoint(new() { X = x, Y = y });

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);
}
