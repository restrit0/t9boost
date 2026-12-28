using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Windows;
using T9Boost.Windows.Glass;

namespace T9Boost.App;

/// <summary>
/// Ciclo real do Windows Glass, com o Windhawk verdadeiro e o Explorador da máquina de testes. Altera a aparência do Windows e derruba o
/// Explorador de propósito: só roda em máquinas descartáveis (CI=true) e com pasta de dados isolada.
/// </summary>
internal sealed partial class GlassSelfTest(string output)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly List<string> _passed = [], _problems = [];
    private readonly Dictionary<string, object> _measures = [];
    private readonly AppPaths _paths = AppPaths.Default;
    private readonly GlassSettings _settings = new() { Enabled = true };
    private GlassManager _manager = null!;

    public static int Run(string output, string stage)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true" || Environment.GetEnvironmentVariable("T9BOOST_DATA") is not { Length: > 0 }) return 87;
        Directory.CreateDirectory(output);
        var paths = AppPaths.Default;
        LocalLog.Initialize(paths.LogDirectory);
        return new GlassSelfTest(output).RunAsync(stage).GetAwaiter().GetResult();
    }

    private async Task<int> RunAsync(string stage)
    {
        try
        {
            _manager = Create();
            switch (stage)
            {
                case "completo": await CycleAsync(CyclePart.All).ConfigureAwait(false); break;
                case "aparencia": await CycleAsync(CyclePart.Looks | CyclePart.Repeat).ConfigureAwait(false); break;
                case "vidro": await CycleAsync(CyclePart.Surfaces).ConfigureAwait(false); break;
                case "ciclo": await CycleAsync(CyclePart.Life | CyclePart.Levels).ConfigureAwait(false); break;
                case "usuario": await PrepareAsync().ConfigureAwait(false); break;
                case "icones" or "pastas" or "zoom":
                    if (stage != "zoom") await TimedAsync("ícones das pastas", FolderIconsAsync).ConfigureAwait(false);
                    if (stage != "pastas") await TimedAsync("zoom", ZoomAsync).ConfigureAwait(false);
                    await _manager.RemoveAsync().ConfigureAwait(false);
                    break;
                case "existente": await ExistingAsync().ConfigureAwait(false); break;
                default: _problems.Add("Etapa desconhecida: " + stage); break;
            }
        }
        catch (Exception e)
        {
            _problems.Add(e.ToString());
        }

        await File.WriteAllTextAsync(Path.Combine(output, $"glass-{stage}.json"), JsonSerializer.Serialize(new { aprovado = _problems.Count == 0, problemas = _problems, conferidos = _passed, medidas = _measures }, Indented)).ConfigureAwait(false);
        return _problems.Count == 0 ? 0 : 2;
    }

    private GlassManager Create(HttpClient? http = null) => GlassService.CreateManager(_paths, new ElevatedRunner(AppContext.BaseDirectory), http);

    /// <summary>Instalação por um usuário comum, sem interface: nenhuma etapa pode exigir administrador.</summary>
    private async Task PrepareAsync()
    {
        Check(!ElevatedRunner.IsAdministrator, "roda como usuário comum");
        await _manager.PrepareAsync(null, default).ConfigureAwait(false);
        Check(_manager.HasOwnComponents, "usuário comum instala sem administrador");
        Check(await _manager.RemoveAsync().ConfigureAwait(false), "usuário comum remove tudo");
    }

    /// <summary>Quanto cada parte demora, para dividir o ciclo entre as máquinas do pipeline com base no que foi medido.</summary>
    private async Task TimedAsync(string name, Func<Task> part)
    {
        var clock = Stopwatch.StartNew();
        await part().ConfigureAwait(false);
        _measures[$"duracao_{name.Replace(' ', '_')}_s"] = (int)clock.Elapsed.TotalSeconds;
    }

    [Flags]
    private enum CyclePart
    {
        /// <summary>Tema escuro e formas da barra.</summary>
        Looks = 1,

        /// <summary>Janelas de pastas e painel com o fundo da barra.</summary>
        Surfaces = 2,

        /// <summary>Instalação que falha, um componente por vez, jogo, religação e queda do Explorador.</summary>
        Life = 4,

        /// <summary>Consumo de cada nível.</summary>
        Levels = 8,

        /// <summary>Ligar e desligar seguidamente e módulo incompatível.</summary>
        Repeat = 16,
        All = Looks | Surfaces | Life | Levels | Repeat,
    }

    /// <summary>Instala, usa, desliga e remove. As partes do meio rodam juntas ou cada uma em uma máquina.</summary>
    private async Task CycleAsync(CyclePart parts)
    {
        var original = WindowsInterface.Transparency;
        WindowsInterface.Transparency = 0;
        var explorer = WindowsInterface.ExplorerProcess;
        var height = TaskbarHeight();
        await CheckClickAsync("barra original").ConfigureAwait(false);
        if (parts.HasFlag(CyclePart.Life)) await TimedAsync("instalação que falha", FailedInstallAsync).ConfigureAwait(false);

        var clock = Stopwatch.StartNew();
        var reading = await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false);
        _measures["primeira_ativacao_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
        ExpectActive(reading, "primeira instalação no nível Leve");
        Check(WindowsInterface.ExplorerProcess == explorer, "o Explorador não foi reiniciado");
        Check(WindowsInterface.Transparency == 1 && WindowsInterface.StartsWithSession, "efeitos de transparência e religação registrados");
        var size = Directory.EnumerateFiles(Path.Combine(_paths.DataDirectory, "Glass"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        _measures["espaco_mb"] = Math.Round(size / 1048576.0, 1);
        Check(size < 60_000_000, "ocupa menos de 60 MB");
        CheckReach();
        await CheckDockAsync(reading, _settings.Dock).ConfigureAwait(false);
        await PhotoAsync("leve").ConfigureAwait(false);
        if (parts.HasFlag(CyclePart.Levels)) await TimedAsync("níveis", LevelsAsync).ConfigureAwait(false);
        if (parts.HasFlag(CyclePart.Looks))
        {
            await TimedAsync("tema", ThemeAsync).ConfigureAwait(false);
            await TimedAsync("formas da barra", DockAsync).ConfigureAwait(false);
        }

        if (parts.HasFlag(CyclePart.Surfaces))
        {
            await TimedAsync("janelas de pastas", FoldersAsync).ConfigureAwait(false);
            await TimedAsync("desfoque do painel", PanelBlurAsync).ConfigureAwait(false);
            await TimedAsync("painel igual à barra", PanelMatchAsync).ConfigureAwait(false);
        }

        if (parts.HasFlag(CyclePart.Life)) await TimedAsync("uso e recuperação", LifeAsync).ConfigureAwait(false);

        await _manager.DisableAsync().ConfigureAwait(false);
        ExpectOriginal("desativar");
        await Task.Delay(1500).ConfigureAwait(false);
        Check(TaskbarHeight() == height, $"a barra volta à altura original: {TaskbarHeight()} de {height}");
        await PhotoAsync("desativado").ConfigureAwait(false);
        if (parts.HasFlag(CyclePart.Surfaces))
        {
            await FollowAsync(_settings).ConfigureAwait(false);
            var folder = await ViewAsync("pastas_desativado").ConfigureAwait(false);
            Check(folder.Through < 0.05 && FolderWindows.Marked().Count == 0, $"as pastas voltam ao fundo do Windows ({folder})");
        }

        if (parts.HasFlag(CyclePart.Repeat)) await TimedAsync("ligar e desligar", RepeatAsync).ConfigureAwait(false);
        var clean = await _manager.RemoveAsync().ConfigureAwait(false);
        Check(!_manager.HasOwnComponents && !IsEngineRunning(), clean ? "remove os componentes" : "remove os componentes, com restos em uso para depois");
        _measures["restos_em_uso"] = !clean;
        WindowsInterface.Transparency = original;
    }

    /// <summary>Sem internet e cancelada no meio, a instalação não deixa nada para trás.</summary>
    private async Task FailedInstallAsync()
    {
        await MeasureAsync("windows_original").ConfigureAwait(false);
        using (var offline = new HttpClient(new Offline()))
        {
            await ExpectFailureAsync(Create(offline), _settings, "falha de conexão").ConfigureAwait(false);
            Check(_manager.Read(_settings).Condition == GlassCondition.Off && !_manager.HasOwnComponents && WindowsInterface.Transparency == 0 && !WindowsInterface.StartsWithSession, "falha de conexão não altera nada");
        }

        using (var cancelled = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
        {
            try
            {
                await _manager.ApplyAsync(_settings, null, cancelled.Token).ConfigureAwait(false);
                _problems.Add("O cancelamento não interrompeu a instalação.");
            }
            catch (OperationCanceledException)
            {
                Check(!_manager.HasOwnComponents && _manager.State is { Active: false, Changing: false } && Directory.GetDirectories(Path.Combine(_paths.DataDirectory, "Glass")).Length == 0, "instalação cancelada não deixa restos");
            }
        }
    }

    private async Task LevelsAsync()
    {
        await MeasureAsync("glass_leve").ConfigureAwait(false);
        foreach (var level in new[] { GlassLevel.Balanced, GlassLevel.Intense })
        {
            ExpectActive(await _manager.ApplyAsync(_settings with { Level = level }, null, default).ConfigureAwait(false), $"nível {level}");
            await PhotoAsync(level == GlassLevel.Balanced ? "equilibrado" : "intenso").ConfigureAwait(false);
            await MeasureAsync(level == GlassLevel.Balanced ? "glass_equilibrado" : "glass_intenso").ConfigureAwait(false);
        }
    }

    /// <summary>Um componente por vez, a pausa para o jogo, a religação ao entrar no Windows e a queda do Explorador.</summary>
    private async Task LifeAsync()
    {
        foreach (var part in Enum.GetValues<GlassPart>())
        {
            var reading = await _manager.ApplyAsync(_settings with { Parts = [part] }, null, default).ConfigureAwait(false);
            Check(reading.Parts.All(p => p.Key == part ? p.Value is GlassPartStatus.Applied or GlassPartStatus.WhenOpened : p.Value == GlassPartStatus.Off), $"componente sozinho: {part} ({reading.Parts[part]})");
            Check(LoadedModules() <= (part == GlassPart.Taskbar ? 3 : 1), $"só o necessário carregado com {part}");
        }

        ExpectActive(await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false), "todos os componentes de volta");
        Check(await _manager.SuspendAsync().ConfigureAwait(false) && _manager.Read(_settings).Condition == GlassCondition.Suspended, "suspende para o jogo");
        Check(!IsEngineRunning() && !InExplorer(), "durante o jogo nada do Windhawk fica em execução nem dentro do Explorador");
        await MeasureAsync("modo_gamer").ConfigureAwait(false);
        ExpectActive(await _manager.ResumeAsync(_settings, default).ConfigureAwait(false), "restaura depois do jogo");
        ExpectActive(Create().Read(_settings), "T9Boost fechado e reaberto lê a situação real");

        // Reinício do computador: o motor não existe mais e só a entrada registrada no Windows o traz de volta.
        await KillEngineAsync().ConfigureAwait(false);
        Check(_manager.Read(_settings).Condition == GlassCondition.Interrupted, "motor encerrado não é mostrado como ativo");
        SaveSettings(_settings);
        using (var session = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, WindowsInterface.RunArgument) { UseShellExecute = false })!) await session.WaitForExitAsync().ConfigureAwait(false);
        ExpectActive(_manager.Read(_settings), "religa ao entrar no Windows e sai");

        new GlassStateStore(Path.Combine(_paths.DataDirectory, "Glass")).Update(s => s with { Changing = true });
        Directory.CreateDirectory(Path.Combine(_paths.DataDirectory, "Glass", "instalando", "resto"));
        ExpectActive(await _manager.ResumeAsync(_settings, default).ConfigureAwait(false), "recupera uma mudança interrompida");
        Check(!Directory.Exists(Path.Combine(_paths.DataDirectory, "Glass", "instalando")), "remove restos de instalação interrompida");

        await CrashAsync().ConfigureAwait(false);
    }

    private async Task RepeatAsync()
    {
        await MeasureAsync("glass_desativado").ConfigureAwait(false);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 3; i++)
        {
            ExpectActive(await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false), $"ativação consecutiva {i + 1}");
            await _manager.DisableAsync().ConfigureAwait(false);
            ExpectOriginal($"desativação consecutiva {i + 1}");
        }

        _measures["ciclo_ligar_desligar_s"] = Math.Round(clock.Elapsed.TotalSeconds / 3, 1);
        await IncompatibleAsync().ConfigureAwait(false);
    }

    /// <summary>A barra em outras medidas, com a bandeja ao lado, e de volta à forma inteira do Windows.</summary>
    private async Task DockAsync()
    {
        foreach (var (name, dock) in new[]
        {
            ("barra-compacta", new DockSettings { Height = 44, IconSize = 22, Spacing = 10, Radius = 22, Bottom = 12, Opacity = 30, Tray = TrayPlacement.Beside }),
            ("barra-grande", new DockSettings { Height = 68, IconSize = 38, Spacing = 24, Radius = 12, Bottom = 4, Opacity = 80, Blur = 40 }),
        })
        {
            var reading = await _manager.ApplyAsync(_settings with { Dock = dock }, null, default).ConfigureAwait(false);
            ExpectActive(reading, name);
            await CheckDockAsync(reading, dock).ConfigureAwait(false);
            await PhotoAsync(name).ConfigureAwait(false);
            await CheckPlacementAsync(name, dock).ConfigureAwait(false);
        }

        // Cada modo da página, e a transparência total na forma flutuante.
        var glass = new DockSettings();
        HashSet<string>? expected = null; // Os programas das duas barras inteiras: uma janela que abriu só por um instante não conta.
        foreach (var (name, dock) in new[]
        {
            ("barra-modo-vidro", glass.Preset(TaskbarMode.Glass, GlassLevel.Light)), ("barra-modo-transparente", glass.Preset(TaskbarMode.Transparent, GlassLevel.Light)), ("barra-modo-dock", glass), ("barra-modo-escuro", glass.Preset(TaskbarMode.DarkDock, GlassLevel.Light)),
            ("barra-modo-icones", glass.Preset(TaskbarMode.IconsOnly, GlassLevel.Light)), ("barra-modo-transparente-centro", glass.Preset(TaskbarMode.Transparent, GlassLevel.Light) with { Enabled = true, Hidden = TaskbarItems.Search }),
        })
        {
            ExpectActive(await _manager.ApplyAsync(_settings with { Dock = dock }, null, default).ConfigureAwait(false), name);
            await Task.Delay(1500).ConfigureAwait(false);
            var buttons = Buttons();
            _measures[name] = string.Join(", ", buttons);
            Check(buttons.Contains("StartButton"), $"{name}: o menu Iniciar continua na barra");
            Check(dock.Hidden.HasFlag(TaskbarItems.Search) != buttons.Contains("SearchButton"), $"{name}: pesquisa {(dock.Hidden.HasFlag(TaskbarItems.Search) ? "oculta" : "visível")}");
            Check(dock.Hidden.HasFlag(TaskbarItems.TaskView) != buttons.Contains("TaskViewButton"), $"{name}: visão de tarefas {(dock.Hidden.HasFlag(TaskbarItems.TaskView) ? "oculta" : "visível")}");
            var shown = buttons.Where(b => b.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase)).ToHashSet();
            if (expected is null || !dock.Enabled)
            {
                expected ??= shown;
                expected.IntersectWith(shown);
                Check(expected.Count >= 3, $"{name}: a barra inteira mostra os programas ({expected.Count})");
            }
            else
            {
                Check(expected.IsSubsetOf(shown), $"{name}: mostra os {expected.Count} programas da barra inteira ({shown.Count})");
            }

            if (dock.Enabled) await CheckPlacementAsync(name, dock).ConfigureAwait(false);
            await PhotoAsync(name).ConfigureAwait(false);
        }
    }

    /// <summary>Barra no centro, ou o conjunto dela com a bandeja, sem uma cobrir a outra e com a bandeja recebendo os cliques.</summary>
    private async Task CheckPlacementAsync(string name, DockSettings dock)
    {
        var bar = FindWindow("Shell_TrayWnd", null);
        WindowInterop.GetWindowRect(bar, out var screen);
        var scale = GetDpiForWindow(bar) / 96.0;
        var items = Elements().Select(e => (Id: e.Current.AutomationId, Type: e.Current.ClassName, Area: e.Current.BoundingRectangle)).ToList();
        var buttons = items.Where(i => i.Type.StartsWith("Taskbar.", StringComparison.Ordinal) || i.Id is "StartButton" or "SearchButton" or "TaskViewButton" or "WidgetsButton").ToList();
        var tray = items.Where(i => i.Type.StartsWith("SystemTray.", StringComparison.Ordinal)).ToList();
        _measures[name + "_posicao"] = $"tela {screen.Left}-{screen.Right}; " + string.Join("; ", items.Select(i => $"{i.Id}|{i.Type}|{i.Area.Left:0}-{i.Area.Right:0}"));
        if (buttons.Count == 0 || tray.Count == 0)
        {
            Check(false, $"{name}: barra e bandeja encontradas ({buttons.Count}, {tray.Count})");
            return;
        }

        double left = buttons.Min(b => b.Area.Left), right = buttons.Max(b => b.Area.Right), trayLeft = tray.Min(t => t.Area.Left), trayRight = tray.Max(t => t.Area.Right);
        Check(right < trayLeft && trayRight <= screen.Right, $"{name}: a bandeja não cobre a barra ({left:0}-{right:0} e {trayLeft:0}-{trayRight:0})");
        var middle = dock.Tray == TrayPlacement.Beside ? (left + trayRight) / 2 : (left + right) / 2;
        var room = dock.Tray == TrayPlacement.Beside || (screen.Right - trayLeft) * 2 + (right - left) + 40 * scale < screen.Right - screen.Left;
        Check(!room || Math.Abs(middle - (screen.Left + screen.Right) / 2.0) < 24 * scale, $"{name}: centralizada ({middle:0} em {screen.Left}-{screen.Right})");
        await CheckClickAsync(name).ConfigureAwait(false);
    }

    /// <summary>Um clique de verdade no relógio, onde quer que ele esteja, abre o painel do Windows. A barra original passa pela mesma prova.</summary>
    private async Task CheckClickAsync(string name)
    {
        var tray = Elements().Select(e => (Type: e.Current.ClassName, Area: e.Current.BoundingRectangle)).Where(i => i.Type.StartsWith("SystemTray.", StringComparison.Ordinal)).ToList();
        if (tray.Count == 0)
        {
            Check(false, $"{name}: relógio encontrado");
            return;
        }

        var clock = tray.MaxBy(t => t.Area.Width).Area;
        SetCursorPos((int)(clock.Left + clock.Width / 2), (int)(clock.Top + clock.Height / 2));
        await Task.Delay(300).ConfigureAwait(false);
        mouse_event(0x0002, 0, 0, 0, 0);
        mouse_event(0x0004, 0, 0, 0, 0);
        var seen = new List<string>();
        for (var i = 0; i < 25 && !seen.Any(IsPanel); i++)
        {
            await Task.Delay(200).ConfigureAwait(false);
            var process = ForegroundProcess();
            if (seen.LastOrDefault() != process) seen.Add(process);
        }

        Check(seen.Any(IsPanel), $"{name}: o clique no relógio abre o painel do Windows ({string.Join(" > ", seen)})");
        keybd_event(0x1B, 0, 0, 0);
        keybd_event(0x1B, 0, 2, 0);
        SetCursorPos(5, 5);
        await Task.Delay(700).ConfigureAwait(false);

        static bool IsPanel(string process) => process is "ShellExperienceHost" or "ShellHost";
    }

    private static string ForegroundProcess()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return "";
        }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, int x, int y, uint data, nuint extra);

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte key, byte scan, uint flags, nuint extra);

    /// <summary>Os botões que o Windows informa às ferramentas de acessibilidade como visíveis na barra.</summary>
    private static HashSet<string> Buttons() => [.. Elements().Select(e => e.Current.AutomationId).Where(id => id.Length > 0)];

    private static List<System.Windows.Automation.AutomationElement> Elements()
    {
        var bar = FindWindow("Shell_TrayWnd", null);
        var found = System.Windows.Automation.AutomationElement.FromHandle(bar).FindAll(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button));
        return [.. found.Cast<System.Windows.Automation.AutomationElement>().Where(e => !e.Current.IsOffscreen && !e.Current.BoundingRectangle.IsEmpty)];
    }

    private async Task CheckDockAsync(GlassReading reading, DockSettings dock)
    {
        Check(reading.DockSize == GlassPartStatus.Applied, $"altura e tamanho dos ícones confirmados: {reading.DockSize}");
        var expected = GlassPlan.Build(GlassLevel.Light, [GlassPart.Taskbar], false, dock).Single(p => p.Module == GlassCatalog.TaskbarSize).Settings.Single(s => s.Name == "TaskbarHeight").Value;
        // O módulo já está em vigor, mas é o Explorador que redimensiona a janela, logo depois.
        var clock = Stopwatch.StartNew();
        while (TaskbarHeight().ToString(System.Globalization.CultureInfo.InvariantCulture) != expected && clock.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(100).ConfigureAwait(false);
        Check(TaskbarHeight().ToString(System.Globalization.CultureInfo.InvariantCulture) == expected, $"a janela da barra tem a altura pedida: {TaskbarHeight()} de {expected}");
    }

    /// <summary>Altura da janela da barra em unidades independentes da escala.</summary>
    private static int TaskbarHeight()
    {
        var bar = FindWindow("Shell_TrayWnd", null);
        return bar != 0 && WindowInterop.GetWindowRect(bar, out var r) ? (int)Math.Round((r.Bottom - r.Top) * 96.0 / GetDpiForWindow(bar)) : 0;
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    /// <summary>Os três níveis no tema escuro, trocado como o usuário faria nas Configurações do Windows.</summary>
    private async Task ThemeAsync()
    {
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var intense = _settings with { Level = GlassLevel.Intense };
        var light = Microsoft.Win32.Registry.GetValue(personalize, "AppsUseLightTheme", 1) ?? 1;
        await SwitchAsync(0).ConfigureAwait(false);
        Check(_manager.NeedsReapply(intense), "a troca de tema do Windows é percebida");
        ExpectActive(await _manager.ResumeAsync(intense, default).ConfigureAwait(false), "acompanha o tema escuro");
        Check(!_manager.NeedsReapply(intense), "o material do tema escuro está em vigor");
        await PhotoAsync("escuro-intenso").ConfigureAwait(false);
        foreach (var level in new[] { GlassLevel.Balanced, GlassLevel.Light })
        {
            ExpectActive(await _manager.ApplyAsync(_settings with { Level = level }, null, default).ConfigureAwait(false), $"nível {level} no tema escuro");
            await PhotoAsync(level == GlassLevel.Balanced ? "escuro-equilibrado" : "escuro-leve").ConfigureAwait(false);
        }

        await DarkFoldersAsync().ConfigureAwait(false);
        await SwitchAsync((int)light).ConfigureAwait(false);

        static async Task SwitchAsync(int value)
        {
            foreach (var name in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) Microsoft.Win32.Registry.SetValue(personalize, name, value, Microsoft.Win32.RegistryValueKind.DWord);
            WindowsInterface.Transparency = 1; // Mesmo aviso que o Windows envia ao trocar de tema.
            await Task.Delay(3000).ConfigureAwait(false);
        }
    }

    /// <summary>Derruba o Explorador com um código de falha, como um módulo incompatível faria.</summary>
    private async Task CrashAsync()
    {
        var ended = new TaskCompletionSource<int>();
        using (ExplorerWatch.Start(ended.SetResult))
        {
            using var explorer = Process.GetProcessById(WindowsInterface.ExplorerProcess!.Value);
            TerminateProcess(explorer.Handle, 0xC0000005);
            var rule = new ExplorerCrashRule();
            rule.Applied(DateTime.UtcNow);
            Check(rule.Exited(await ended.Task.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false), DateTime.UtcNow), "o travamento do Explorador é percebido por evento");
        }

        for (var i = 0; i < 60 && WindowsInterface.ExplorerProcess is null; i++) await Task.Delay(500).ConfigureAwait(false);
        if (WindowsInterface.ExplorerProcess is null) Process.Start("explorer.exe").Dispose();
        await Task.Delay(8000).ConfigureAwait(false);
        var reading = await _manager.BlockExplorerAsync(_settings).ConfigureAwait(false);
        await Task.Delay(3000).ConfigureAwait(false);
        reading = _manager.Read(_settings);
        Check(reading.Parts[GlassPart.Explorer] == GlassPartStatus.Incompatible && reading.Parts[GlassPart.Taskbar] == GlassPartStatus.Incompatible && reading.Parts[GlassPart.StartMenu] is GlassPartStatus.Applied or GlassPartStatus.WhenOpened, "desliga só o que atua no Explorador e mantém o restante");
        Check(reading.HasBlocked && _manager.RetryAtUtc > DateTime.UtcNow.AddHours(1), "a nova tentativa fica marcada para o dia seguinte");
        Check((await _manager.ResumeAsync(_settings, default).ConfigureAwait(false)).HasBlocked, "abrir de novo no mesmo dia não insiste");

        // Uma atualização do T9Boost, ou um estado gravado por uma versão que nunca tentava de novo.
        var state = new GlassStateStore(Path.Combine(_paths.DataDirectory, "Glass"));
        state.Update(s => s with { BlockedBy = null });
        ExpectWhole(await _manager.ResumeAsync(_settings, default).ConfigureAwait(false), "depois de uma atualização, a barra e o zoom voltam sozinhos");

        // O módulo do zoom sumiu com o restante de pé: antes, isso passava por normal.
        File.Delete(Path.Combine(_paths.DataDirectory, "Glass", "Windhawk", "AppData", "Engine", "Mods", GlassCatalog.TaskbarZoom.Id + ".ini"));
        for (var i = 0; i < 40 && _manager.Read(_settings).IsWhole; i++) await Task.Delay(500).ConfigureAwait(false);
        Check(!_manager.Read(_settings).IsWhole, "a falta do zoom é percebida");
        ExpectWhole(await _manager.ResumeAsync(_settings, default).ConfigureAwait(false), "o zoom que faltava volta ao abrir o T9Boost");

        await _manager.BlockExplorerAsync(_settings).ConfigureAwait(false);
        _manager.RetryAll();
        ExpectWhole(await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false), "nova tentativa pedida pelo usuário");

        void ExpectWhole(GlassReading now, string what)
        {
            ExpectActive(now, what);
            Check(now is { IsWhole: true, HasBlocked: false, Zoom: GlassPartStatus.Applied }, $"{what}: zoom {now.Zoom}");
        }
    }

    /// <summary>Uma biblioteca inválida impede todos os módulos de carregar, como ocorreria em um Windows incompatível.</summary>
    private async Task IncompatibleAsync()
    {
        var library = Directory.GetFiles(Path.Combine(_paths.DataDirectory, "Glass", "Windhawk", "AppData", "Engine", "Mods"), "libc++.whl", SearchOption.AllDirectories).Single();
        var bytes = await File.ReadAllBytesAsync(library).ConfigureAwait(false);
        var aside = library + "." + Guid.NewGuid().ToString("N");
        File.Move(library, aside);
        await File.WriteAllTextAsync(library, "inválida").ConfigureAwait(false);
        await ExpectFailureAsync(_manager, _settings, "módulos incompatíveis").ConfigureAwait(false);
        ExpectOriginal("módulos incompatíveis: volta à aparência original");
        Check(_manager.State.Blocked.Count > 0, "não insiste na mesma versão do Windows");
        File.Delete(library);
        await File.WriteAllBytesAsync(library, bytes).ConfigureAwait(false);
        foreach (var part in Enum.GetValues<GlassPart>()) _manager.Retry(part);
    }

    /// <summary>Com um Windhawk do usuário já instalado ou aberto, preparado pelo roteiro de teste com um módulo próprio.</summary>
    private async Task ExistingAsync()
    {
        var (kind, install) = _manager.FindHost();
        Check(kind != GlassHostKind.Own && install is not null, $"encontra o Windhawk do usuário ({kind} {install?.Version})");
        var parts = _settings with { Parts = [GlassPart.Explorer, GlassPart.Taskbar, GlassPart.StartMenu] };
        Check(_manager.Read(parts).Parts[GlassPart.Taskbar] == GlassPartStatus.UserOwned, "reconhece o módulo que já era do usuário");
        var reading = await _manager.ApplyAsync(parts, null, default).ConfigureAwait(false);
        Check(!_manager.HasOwnComponents, "não instala um segundo Windhawk");
        Check(reading.Parts[GlassPart.Explorer] == GlassPartStatus.Applied && reading.Parts[GlassPart.Taskbar] == GlassPartStatus.UserOwned && reading.Parts[GlassPart.StartMenu] is GlassPartStatus.Applied or GlassPartStatus.WhenOpened, $"aplica pelo Windhawk do usuário ({string.Join(", ", reading.Parts.Select(p => $"{p.Key}={p.Value}"))})");
        Check(_manager.CanSuspend == (kind == GlassHostKind.Portable), "suspensão oferecida só quando não exige administrador");
        if (_manager.CanSuspend)
        {
            Check(await _manager.SuspendAsync().ConfigureAwait(false), "suspende apenas os próprios módulos");
            Check((await _manager.ResumeAsync(parts, default).ConfigureAwait(false)).Parts[GlassPart.Explorer] == GlassPartStatus.Applied, "restaura no Windhawk do usuário");
        }

        reading = await _manager.ApplyAsync(parts with { Level = GlassLevel.Balanced, Parts = [GlassPart.Explorer] }, null, default).ConfigureAwait(false);
        Check(reading.Parts[GlassPart.Explorer] == GlassPartStatus.Applied && _manager.State.Active, "muda nível e componentes");
        await _manager.RemoveAsync().ConfigureAwait(false);
        Check(_manager.State is { Active: false } && _manager.Read(parts).Parts is { } after && after[GlassPart.Explorer] == GlassPartStatus.Off && after[GlassPart.Taskbar] == GlassPartStatus.UserOwned, "remove só o que criou e mantém o módulo do usuário");
        Check(IsEngineRunning(), "o Windhawk do usuário continua aberto");
    }

    private void Check(bool condition, string description) => (condition ? _passed : _problems).Add(description);

    private void ExpectActive(GlassReading reading, string description) =>
        Check(reading.Condition == GlassCondition.Active && reading.Parts.Values.All(s => s is GlassPartStatus.Applied or GlassPartStatus.WhenOpened), $"{description}: {reading.Condition} {string.Join(", ", reading.Parts.Select(p => $"{p.Key}={p.Value}"))}");

    private void ExpectOriginal(string description)
    {
        var (state, engine, explorer, session, transparency) = (_manager.State, IsEngineRunning(), InExplorer(), WindowsInterface.StartsWithSession, WindowsInterface.Transparency);
        var original = state is { Active: false, Changing: false } && !engine && !explorer && !session && transparency == 0;
        Check(original, $"{description}: aparência original, sem motor e sem religação" + (original ? "" : $" ({state}; motor {engine}; no Explorador {explorer}; religação {session}; transparência {transparency})"));
    }

    private async Task ExpectFailureAsync(GlassManager manager, GlassSettings settings, string description)
    {
        try
        {
            await manager.ApplyAsync(settings, null, default).ConfigureAwait(false);
            _problems.Add(description + ": deveria ter falhado");
        }
        catch (GlassException e)
        {
            Check(e.Message.Length > 0, $"{description}: \"{e.Message}\"");
        }
    }

    /// <summary>Nenhum processo fora da interface do Windows pode ter o motor carregado.</summary>
    private void CheckReach()
    {
        var reached = Process.GetProcesses().Where(HasEngine).Select(p => p.ProcessName + ".exe").Distinct().ToList();
        _measures["processos_alcancados"] = reached;
        Check(reached.Count > 0 && reached.All(p => p == "windhawk.exe" || GlassCatalog.Processes.Contains(p, StringComparer.OrdinalIgnoreCase)), "o motor só entra na interface do Windows");
    }

    private static bool HasEngine(Process process)
    {
        try
        {
            return process.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Equals("windhawk.dll", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool InExplorer() => Process.GetProcessesByName("explorer").Any(HasEngine);
    private static bool IsEngineRunning() => Process.GetProcessesByName("windhawk").Length > 0;

    private int LoadedModules()
    {
        var modules = Process.GetProcessesByName("explorer").SelectMany(p => p.Modules.Cast<ProcessModule>()).Select(m => m.ModuleName).Where(n => GlassModule.IsOurs(n)).Distinct().ToList();
        return modules.Count;
    }

    private static async Task KillEngineAsync()
    {
        foreach (var process in Process.GetProcessesByName("windhawk")) process.Kill();
        await Task.Delay(4000).ConfigureAwait(false);
    }

    private void SaveSettings(GlassSettings glass) => new Core.Persistence.SettingsStore(new Core.Persistence.Database(_paths.DatabaseFile)).Update(s => s with { Glass = glass });

    /// <summary>
    /// Memória privada e tempo de processador de tudo o que desenha a interface, parada e com uma janela do Explorador em movimento.
    /// Sem placa de vídeo, o processador também faz a composição: os números são um teto, não o que se vê em um computador comum.
    /// </summary>
    private async Task MeasureAsync(string name)
    {
        await Task.Delay(3000).ConfigureAwait(false);
        var before = Snapshot();
        await Task.Delay(6000).ConfigureAwait(false);
        var idle = Snapshot();
        var window = VisibleFolder();
        var clock = Stopwatch.StartNew();
        var x = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(4))
        {
            x = (x + 8) % 240;
            if (window != 0) SetWindowPos(window, 0, 120 + x, 80, 0, 0, 0x0001 | 0x0004 | 0x0010);
            await Task.Delay(16).ConfigureAwait(false);
        }

        var moving = Snapshot();
        _measures[name] = new
        {
            memoria_mb = Math.Round(idle.Memory / 1048576.0, 1),
            cpu_parado_percentual = Percent(idle.Processor - before.Processor, 6),
            cpu_janela_em_movimento_percentual = Percent(moving.Processor - idle.Processor, 4),
            janela_encontrada = window != 0,
        };

        static double Percent(TimeSpan used, double seconds) => Math.Round(100 * used.TotalSeconds / (seconds * Environment.ProcessorCount), 2);
    }

    private static (long Memory, TimeSpan Processor) Snapshot()
    {
        var (memory, processor) = (0L, TimeSpan.Zero);
        foreach (var name in GlassCatalog.Processes.Select(Path.GetFileNameWithoutExtension).Append("windhawk").Append("dwm"))
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        memory += process.PrivateMemorySize64;
                        processor += process.TotalProcessorTime;
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                    {
                        // Fechou durante a leitura, ou é do sistema e só um administrador lê.
                    }
                }

        return (memory, processor);
    }

    /// <summary>Pede ao roteiro de teste que fotografe a tela e espera ele terminar.</summary>
    private async Task PhotoAsync(string name)
    {
        var request = Path.Combine(output, name + ".foto");
        await File.WriteAllTextAsync(request, "").ConfigureAwait(false);
        for (var i = 0; i < 240 && File.Exists(request); i++) await Task.Delay(500).ConfigureAwait(false);
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new HttpRequestException("sem conexão");
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint process, uint code);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string type, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
