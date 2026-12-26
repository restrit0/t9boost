using System.Diagnostics;
using System.IO;
using T9Boost.App.Experience;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Cursors;
using T9Boost.Core.Experience;
using T9Boost.Core.Recovery;
using T9Boost.Windows.Desktop;
using T9Boost.Windows.Glass;

namespace T9Boost.App;

/// <summary>macOS Experience com a barra, os atalhos, o mouse e um programa de verdade. No fim, o perfil completo, com o Windhawk real.</summary>
internal sealed partial class SelfTest
{
    private ExperienceController Mac => services.Experience;
    private static T9Boost.Core.Performance.ScreenArea Primary => Screens.All().First(s => s.IsPrimary);

    private async Task ExperienceAsync()
    {
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        await IdleAsync(page);
        page.SetTabCommand.Execute("Mac");
        var tab = page.Mac;
        var free = Primary;
        Expect(Mac.Start() is null, "O macOS Experience avisou de uma falha que não houve.");
        Expect(!Mac.Options.Enabled && Mac.Bars.Count == 0, "O macOS Experience não começa desligado.");
        await tab.SetProfileCommand.ExecuteAsync("Lite");
        await tab.ToggleCommand.ExecuteAsync(null);
        await Task.Delay(1500);
        Expect(Mac.Options is { Enabled: true, Started: ExperienceParts.None } && !Desk.Options.Enabled && !services.Settings.Current.Glass.Enabled, "O perfil Lite mudou o Windows.");
        CheckBar(free, "perfil Lite");
        Capture("mac-1-pagina");
        foreach (var (offset, name) in new[] { (650.0, "mac-2-pagina"), (1300.0, "mac-3-pagina"), (1950.0, "mac-4-pagina") })
        {
            Scroll(app.Window!, offset);
            await Task.Delay(300);
            Capture(name);
        }

        Mac.Save(e => e.With(ExperienceProfile.Balanced));
        Mac.Save(e => e with { MenuBar = e.MenuBar with { ShowSystem = true } });
        app.Window!.Close();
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
            await Task.Delay(3500);
            Step("macOS Experience: barra superior");
            await MenuBarAsync(front);
            Step("macOS Experience: central de controle");
            await ControlCenterAsync();
            Step("macOS Experience: pesquisa");
            await SpotlightAsync();
            Step("macOS Experience: cantos");
            await CornersAsync(free);
            Step("macOS Experience: jogo");
            await ExperienceGameAsync(program, free);
        }
        finally
        {
            if (!program.HasExited) program.Kill();
        }

        Step("macOS Experience: temas");
        await ThemesAsync(tab);
        Step("macOS Experience: recuperação");
        await ExperienceRecoveryAsync(free);
        Step("macOS Experience: experiência completa");
        await FullExperienceAsync(tab, free);
        app.ShowWindow();
        await Task.Delay(800);
    }

    private void CheckBar(T9Boost.Core.Performance.ScreenArea free, string when)
    {
        if (Mac.Bars.Count != 1)
        {
            Expect(false, $"{when}: {Mac.Bars.Count} barras superiores.");
            return;
        }

        var bar = Mac.Bars.Values.Single();
        var screen = Screens.BoundsOf(Primary.Id);
        Expect(bar.IsVisible && bar.IsReserved && bar.Area.Top == screen.Top && bar.Area.Left == screen.Left && bar.Area.Right == screen.Right, $"{when}: a barra superior está em {bar.Area.Left},{bar.Area.Top} a {bar.Area.Right}.");
        Expect(Primary.Top == bar.Area.Bottom && Primary.Bottom == free.Bottom, $"{when}: a área livre começa em {Primary.Top}, e a barra termina em {bar.Area.Bottom}.");
    }

    private async Task MenuBarAsync(nint front)
    {
        var bar = Mac.Bars.Values.Single();
        Expect(ActiveWindow.VisibleBounds(front) is { } b && b.Top >= bar.Area.Bottom - 1, "Uma janela maximizada ficou por baixo da barra superior.");
        Expect(Mac.Current?.Handle == front && Mac.Bar.App.Length > 0, $"A barra não mostra o programa em uso: {Mac.Bar.App}.");
        Expect(Mac.Bar.System.Contains("CPU", StringComparison.Ordinal), "As leituras não chegaram à barra.");
        _measures["mac_barra"] = $"{Mac.Bar.App} | {string.Join(", ", Mac.Bar.Menus.Select(m => m.Text))} | {Mac.Bar.System} | {Mac.Bar.NetworkTip} | {Mac.Bar.Date} {Mac.Bar.Clock}";
        CaptureScreen("mac-5-barra");
        (_measures["memoria_mac_mb"], _measures["cpu_mac_percentual"]) = (PrivateMegabytes(), await CpuAsync(TimeSpan.FromSeconds(12)));

        // Um item marcável do menu do próprio programa, acionado pela barra e lido de volta.
        Expect(Mac.Bar.Menus.Count > 0, "O menu do programa clássico não foi lido.");
        foreach (var menu in Mac.Bar.Menus)
        {
            var items = ClassicMenu.Open(front, menu);
            if (items.FirstOrDefault(i => i is { Command: > 0, Enabled: true } && (i.Text.Contains("Wrap", StringComparison.OrdinalIgnoreCase) || i.Text.Contains("Quebra", StringComparison.OrdinalIgnoreCase))) is not { } wrap) continue;
            Expect(ClassicMenu.Invoke(front, wrap), "O programa recusou um comando do menu.");
            await Task.Delay(700);
            var after = ClassicMenu.Bar(front).Where(m => m.Text == menu.Text).SelectMany(m => ClassicMenu.Open(front, m)).FirstOrDefault(i => i.Text == wrap.Text);
            Expect(after is not null && after.Checked != wrap.Checked, "O comando do menu não teve efeito no programa.");
            _measures["mac_menu_acionado"] = $"{menu.Text} > {wrap.Text}: {wrap.Checked} -> {after?.Checked}";
        }

        await ClickAsync(bar.Area.Left + 24, (bar.Area.Top + bar.Area.Bottom) / 2);
        await Task.Delay(700);
        Expect(Mac.Menus.IsOpen, "O clique no símbolo do T9 não abriu o menu.");
        CaptureScreen("mac-6-menu-t9");
        Mac.Menus.Close();
        await Task.Delay(400);
        Expect(WindowInterop.GetForegroundWindow() != bar.Handle, "A barra tirou o foco do programa.");
    }

    private async Task ControlCenterAsync()
    {
        await PressAsync(0x11, 0x12, 0x43);
        await Task.Delay(1800);
        if (Mac is not { PopupKind: "Center", PopupModel: ControlCenterViewModel center, Popup: { } popup })
        {
            Expect(false, $"O atalho não abriu a central de controle. {Mac.PopupError}");
            return;
        }

        var area = popup.Area;
        Expect(area.Right <= Primary.Right && area.Top >= Primary.Top && area.Bottom <= Primary.Bottom && area.Bottom - area.Top > 200, $"A central ficou em {area.Left},{area.Top} a {area.Right},{area.Bottom}.");
        _measures["mac_central"] = $"som {(center.HasVolume ? center.Device : "não há")}, brilho {(center.HasBrightness ? "sim" : "não há")}, Wi-Fi {center.WiFi.State}, Bluetooth {center.Bluetooth.State}, perfis {center.HasProfiles}, {center.Load}";
        var dark = WindowsInterface.IsDark;
        Expect(center.Dark.IsOn == dark, "A central não leu o tema do Windows.");
        CaptureScreen("mac-7-central");
        await center.Dark.PressCommand.ExecuteAsync(null);
        await Task.Delay(1200);
        Expect(WindowsInterface.IsDark != dark && center.Dark.IsOn != dark, "A central não trocou o tema do Windows.");
        await PressAsync(0x1B);
        await Task.Delay(700);
        Expect(Mac.Popup is null, "Esc não fechou a central.");
        var change = services.Changes.Active().SingleOrDefault(c => c.Kind == ChangeKind.Theme);
        Expect(change is not null, "A troca de tema não foi registrada para o T9Recovery.");
        CaptureScreen("mac-8-outro-tema");
        app.Model.Navigate("Recovery");
        var recovery = (RecoveryViewModel)app.Model.Page;
        await IdleAsync(recovery);
        if (recovery.Changes.SingleOrDefault(c => c.Change.Kind == ChangeKind.Theme) is { } row) await recovery.RevertCommand.ExecuteAsync(row);
        else Expect(false, "A troca de tema não aparece no T9Recovery.");
        Expect(WindowsInterface.IsDark == dark && services.Changes.Active().All(c => c.Kind != ChangeKind.Theme), "O T9Recovery não devolveu o tema.");
    }

    private async Task SpotlightAsync()
    {
        await PressAsync(0x12, 0x20);
        await Task.Delay(1500);
        if (Mac is not { PopupKind: "Spotlight", PopupModel: SpotlightViewModel search, Popup: { } popup })
        {
            Expect(false, $"O atalho não abriu a pesquisa. {Mac.PopupError}");
            return;
        }

        await PressAsync(0x39);
        await PressAsync(0x38);
        await Task.Delay(300);
        Expect(search.Query == "98", $"O teclado não chegou à pesquisa: \"{search.Query}\".");
        for (var i = 0; i < 60 && Mac.Apps.Count == 0; i++) await Task.Delay(200);
        _measures["mac_aplicativos"] = Mac.Apps.Count;
        Expect(Mac.Apps.Count > 5, $"A pesquisa encontrou {Mac.Apps.Count} aplicativos.");
        var found = new List<string>();
        foreach (var (text, wanted) in new[] { ("12*3", "36"), ("10 km em milhas", "6,21"), ("limpeza", "Limpeza"), ("bluetooth", "Bluetooth"), ("bloquear", "Bloquear"), ("github.com", "github.com") })
        {
            search.Query = text;
            await Task.Delay(120);
            Expect(search.Hits.Take(3).Any(h => h.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase)), $"Pesquisar \"{text}\" trouxe {string.Join(", ", search.Hits.Take(3).Select(h => h.Title))}.");
            found.Add($"{text}: {search.Hits.FirstOrDefault()?.Title}");
        }

        search.Query = Mac.Apps[0].App.Name;
        await Task.Delay(1500);
        Expect(search.Hits.Any(h => h.Kind == "Aplicativo" && h.Title == Mac.Apps[0].App.Name), "Um aplicativo instalado não foi encontrado.");
        search.Query = "note";
        await Task.Delay(3000);
        _measures["mac_pesquisa"] = string.Join("; ", found) + $"; arquivos: {(search.Note.Length > 0 ? search.Note : search.Hits.Count(h => h.Folder is not null).ToString(System.Globalization.CultureInfo.InvariantCulture))}";
        CaptureScreen("mac-9-pesquisa");
        var area = popup.Area;
        await ClickAsync(area.Left - 120, area.Bottom + 60);
        await Task.Delay(700);
        Expect(Mac.Popup is null, "Clicar fora não fechou a pesquisa.");
    }

    private async Task CornersAsync(T9Boost.Core.Performance.ScreenArea free)
    {
        var screen = Screens.BoundsOf(Primary.Id);
        Mac.Save(e => e with { Corners = new() { TopRight = CornerAction.ControlCenter } });
        await Task.Delay(500);
        SetCursorPos(screen.Right - 1, screen.Top);
        await Task.Delay(1500);
        Expect(Mac.PopupKind == "Center", "O canto não abriu a central de controle.");
        await PressAsync(0x1B);
        await Task.Delay(1200);
        Expect(Mac.Popup is null, "O canto acionou de novo com o ponteiro parado.");
        Mac.Save(e => e with { Corners = new(), MenuBar = e.MenuBar with { AutoHide = true } });
        SetCursorPos(screen.Right / 2, screen.Bottom / 2);
        await Task.Delay(1500);
        var bar = Mac.Bars.Values.Single();
        Expect(bar.IsHidden && !bar.IsReserved && Primary.Top == free.Top, "A ocultação automática não devolveu o espaço.");
        SetCursorPos(screen.Right / 2, screen.Top);
        await Task.Delay(700);
        Expect(!bar.IsHidden && bar.Area.Top == screen.Top, "A barra oculta não apareceu com o ponteiro no topo.");
        SetCursorPos(screen.Right / 2, screen.Bottom / 2);
        await Task.Delay(700);
        Expect(bar.IsHidden && bar.Area.Bottom <= screen.Top, "A barra não se escondeu de novo.");
        Mac.Save(e => e with { MenuBar = e.MenuBar with { AutoHide = false } });
        await Task.Delay(800);
        Expect(!Mac.IsWatchingPointer, "O ponteiro continuou sendo acompanhado sem necessidade.");
        CheckBar(free, "depois da ocultação automática");
    }

    /// <summary>Com um jogo aberto não sobra janela, atalho nem espaço reservado.</summary>
    private async Task ExperienceGameAsync(Process program, T9Boost.Core.Performance.ScreenArea free)
    {
        var file = program.MainModule!.FileName;
        var (added, clock) = (services.Guard.Added, Stopwatch.StartNew());
        services.Guard.Added = () => [file];
        while (Mac.Bars.Count > 0 && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(300);
        await Task.Delay(500);
        Expect(Mac.Bars.Count == 0 && Mac.IsHeldByGame && !Mac.HasSpotlightKey && !Mac.HasCenterKey && Primary.Top == free.Top, "O macOS Experience não saiu ao abrir um jogo.");
        services.Guard.Added = added;
        program.Kill();
        clock.Restart();
        while (Mac.Bars.Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(300);
        await Task.Delay(500);
        CheckBar(free, "depois do jogo");
        Expect(Mac.HasSpotlightKey && Mac.HasCenterKey, "Os atalhos não voltaram depois do jogo.");
    }

    private async Task ThemesAsync(ExperienceViewModel tab)
    {
        var file = Path.Combine(output, "exemplo.t9tema");
        Mac.Save(e => e with { Surface = e.Surface with { Radius = 11 } });
        tab.ThemeName = "Do autoteste";
        tab.SaveThemeCommand.Execute(null);
        await File.WriteAllTextAsync(file, tab.Themes.Single().ToJson());
        tab.DeleteThemeCommand.Execute(tab.Themes.Single());
        Mac.Save(e => e.With(ExperienceProfile.Lite));
        tab.Import(file);
        Expect(tab.Themes is [{ Name: "Do autoteste", Surface.Radius: 11 }], "O tema exportado não voltou igual.");
        await tab.ApplyThemeCommand.ExecuteAsync(tab.Themes[0]);
        Expect(Mac.Options is { Profile: ExperienceProfile.Balanced, Surface.Radius: 11 }, "O tema não foi aplicado.");
        await File.WriteAllTextAsync(file, "isto não é um tema");
        tab.Import(file);
        Expect(tab.Themes.Count == 1, "Um arquivo que não é tema foi aceito.");
        tab.DeleteThemeCommand.Execute(tab.Themes[0]);
    }

    /// <summary>Explorador reiniciado, processo encerrado à força e ciclos seguidos: o espaço da tela sempre volta.</summary>
    private async Task ExperienceRecoveryAsync(T9Boost.Core.Performance.ScreenArea free)
    {
        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            foreach (var explorer in Process.GetProcessesByName("explorer")) explorer.Kill();
            for (var i = 0; i < 60 && Process.GetProcessesByName("explorer").Length == 0; i++) await Task.Delay(250);
            if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe").Dispose();
            await Task.Delay(8000);
            CheckBar(free, "depois de reiniciar o Explorador");
        }

        await SwitchAsync(4);
        var (memory, objects) = (Used(), Objects());
        await SwitchAsync(12);
        var (grown, added) = (Used() - memory, Objects() - objects);
        (_measures["mac_12_ciclos_kb"], _measures["mac_12_ciclos_objetos"]) = (grown / 1024, added);
        Expect(grown < 4 * 1024 * 1024 && added < 40, $"Ligar e desligar o macOS Experience 12 vezes deixou {grown / 1024} KB e {added} objetos do Windows.");
        Mac.SetEnabled(false);
        await Task.Delay(1000);
        Expect(Mac.Bars.Count == 0 && Mac.Glass.IsEmpty && (Primary.Top, Primary.Bottom) == (free.Top, free.Bottom), "Desligar não devolveu a área da tela.");
        if (Environment.GetEnvironmentVariable("CI") != "true") return;

        using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--autoteste-barra") { UseShellExecute = false })!;
        for (var i = 0; i < 50 && Primary.Top == free.Top; i++) await Task.Delay(200);
        Expect(Primary.Top != free.Top, "O processo de apoio não reservou o topo da tela.");
        other.Kill();
        var clock = Stopwatch.StartNew();
        while (Primary.Top != free.Top && clock.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(200);
        _measures["mac_espaco_apos_encerramento_forcado"] = Primary.Top == free.Top ? $"voltou sozinho em {clock.Elapsed.TotalSeconds:0.0} s" : "não voltou sozinho em 15 s";
        Expect(Primary.Top == free.Top, "Com o T9Boost encerrado à força, o Windows não devolveu o topo da tela.");

        async Task SwitchAsync(int times)
        {
            for (var i = 0; i < times; i++)
            {
                Mac.SetEnabled(false);
                await Task.Delay(150);
                Mac.SetEnabled(true);
                await Task.Delay(300);
            }

            await Task.Delay(500);
        }

        static int Objects()
        {
            var process = Process.GetCurrentProcess().Handle;
            return (int)(GetGuiResources(process, 0) + GetGuiResources(process, 1));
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

    /// <summary>Tudo de uma vez: barra, central, pesquisa, vidro, dock, widgets e cursor. E tudo de volta.</summary>
    private async Task FullExperienceAsync(ExperienceViewModel tab, T9Boost.Core.Performance.ScreenArea free)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        await tab.SetProfileCommand.ExecuteAsync("Full");
        var clock = Stopwatch.StartNew();
        app.ShowWindow();
        var turning = tab.ToggleCommand.ExecuteAsync(null);
        while (app.Model.Dialog is null && !turning.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(60)) await Task.Delay(200);
        Expect(app.Model.Dialog?.Title == "Ativar o Windows Glass?", "A experiência completa não pediu confirmação antes de baixar o Windhawk.");
        app.Model.AnswerCommand.Execute("true");
        await turning.WaitAsync(TimeSpan.FromMinutes(6));
        app.Window!.Close();
        _measures["mac_completo_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
        await Task.Delay(4000);
        const ExperienceParts all = ExperienceParts.Glass | ExperienceParts.Widgets | ExperienceParts.Cursor;
        Expect(Mac.Options.Started == all && services.Settings.Current is { Glass.Enabled: true, Cursor.Style: CursorStyle.MacOS } && Desk.IsOpen, $"A experiência completa ligou só {Mac.Options.Started}.");
        Expect(Mac.Bars.Count == 1 && Primary.Top > free.Top, "A barra superior não abriu na experiência completa.");
        CaptureScreen("mac-10-completo");
        (_measures["memoria_mac_completo_mb"], _measures["cpu_mac_completo_percentual"]) = (PrivateMegabytes(), await CpuAsync(TimeSpan.FromSeconds(10)));
        await tab.ToggleCommand.ExecuteAsync(null);
        await Task.Delay(2500);
        Expect(Mac.Options is { Enabled: false, Started: ExperienceParts.None } && services.Settings.Current is { Glass.Enabled: false, Cursor.Style: CursorStyle.Windows } && !Desk.IsOpen, $"Desligar a experiência completa deixou {Mac.Options.Started}.");
        Expect((Primary.Top, Primary.Bottom) == (free.Top, free.Bottom), $"A área da tela não voltou: {Primary.Top} a {Primary.Bottom}, era {free.Top} a {free.Bottom}.");
        CaptureScreen("mac-11-desligado");
        Mac.Save(_ => new());
        Desk.Save(_ => new());
    }

    private static async Task ClickAsync(int x, int y)
    {
        SetCursorPos(x, y);
        await Task.Delay(150);
        mouse_event(0x0002, 0, 0, 0, 0);
        mouse_event(0x0004, 0, 0, 0, 0);
    }

    private static async Task PressAsync(params byte[] keys)
    {
        foreach (var key in keys) keybd_event(key, 0, 0, 0);
        await Task.Delay(40);
        foreach (var key in keys.Reverse()) keybd_event(key, 0, 2, 0);
        await Task.Delay(60);
    }
}
