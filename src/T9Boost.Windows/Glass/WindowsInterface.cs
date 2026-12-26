using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Core.Recovery;

namespace T9Boost.Windows.Glass;

/// <summary>O que o Windows Glass lê e ajusta na interface do Windows.</summary>
public static unsafe partial class WindowsInterface
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunName = "T9Boost Windows Glass";
    public const string RunArgument = "--iniciar-glass";

    public static int Build => Environment.OSVersion.Version.Build;

    /// <summary>Compilação com a revisão, que muda a cada atualização mensal.</summary>
    public static string BuildWithRevision
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return $"{Build}.{key?.GetValue("UBR") ?? 0}";
        }
    }

    /// <summary>Tema dos aplicativos. Sem o valor, o Windows usa o claro.</summary>
    public static bool IsDark => Read("AppsUseLightTheme") == 0;

    /// <summary>Tema da barra de tarefas, que o Windows deixa escolher à parte do tema dos aplicativos.</summary>
    public static bool IsTaskbarDark => Read("SystemUsesLightTheme") == 0;

    /// <summary>"Efeitos de transparência" do Windows. Desligado, nenhum material transparente é desenhado.</summary>
    public static int Transparency
    {
        get => Read("EnableTransparency") ?? 1;
        set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Personalize)) key.SetValue("EnableTransparency", value, RegistryValueKind.DWord);
            AnnounceColors();
        }
    }

    /// <summary>O Windows está desenhando materiais transparentes. A economia de energia também os desliga, com os efeitos ligados nas configurações.</summary>
    public static bool HasEffects
    {
        get
        {
            if (Transparency == 0) return false;
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            return key?.GetValue("EnergySaverState") is not 1 && !(GetSystemPowerStatus(out var power) != 0 && power.Saver != 0);
        }
    }

    /// <summary>Volta ao tema registrado. Um valor que não existia deixa de existir.</summary>
    public static bool RestoreTheme(SettingChange change, ChangeStore changes)
    {
        if (change.Kind != ChangeKind.Theme || change.Original.Split(',') is not [("0" or "1" or ""), ("0" or "1" or "")]) return false;
        Write(change.Original);
        if (ColorModes != change.Original) return false;
        changes.MarkReverted(change.Id);
        return true;
    }

    /// <summary>Tema dos aplicativos e o da barra de tarefas, nesta ordem.</summary>
    private static string ColorModes => $"{Read("AppsUseLightTheme")},{Read("SystemUsesLightTheme")}";

    private static void Write(string modes)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Personalize))
            foreach (var (name, value) in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }.Zip(modes.Split(',')))
                if (value.Length == 0) key.DeleteValue(name, throwOnMissingValue: false);
                else key.SetValue(name, value == "1" ? 1 : 0, RegistryValueKind.DWord);
        AnnounceColors();
    }

    /// <summary>Quem administra o PC mandou o Windows desenhar os materiais mesmo sem placa de vídeo.</summary>
    public static bool ForcesEffects
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\DWM");
            return key?.GetValue("ForceEffectMode") is 2;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte Line, Battery, Percent, Saver;
        public int Seconds, FullSeconds;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetSystemPowerStatus(out PowerStatus status);

    private static void AnnounceColors()
    {
        const uint settingChange = 0x001A, abortIfHung = 2;
        fixed (char* area = "ImmersiveColorSet") _ = SendMessageTimeout(0xFFFF, settingChange, 0, (nint)area, abortIfHung, 2000, out _);
    }

    /// <summary>Ao entrar no Windows, o T9Boost liga o efeito e sai; nada dele fica aberto por causa disso.</summary>
    public static bool StartsWithSession
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
    }

    public static void SetStartWithSession(string? executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (executable is null) key.DeleteValue(RunName, throwOnMissingValue: false);
        else key.SetValue(RunName, $"\"{executable}\" {RunArgument}");
    }

    /// <summary>O Explorador que desenha a barra de tarefas desta sessão.</summary>
    public static int? ExplorerProcess
    {
        get
        {
            var window = GetShellWindow();
            if (window == 0) return null;
            _ = Native.GetWindowThreadProcessId(window, out var id);
            return id == 0 ? null : (int)id;
        }
    }

    /// <summary>O Explorador tem carregada alguma biblioteca desta pasta?</summary>
    internal static bool ExplorerUses(string folder)
    {
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("explorer"))
            using (process)
            {
                try
                {
                    if (process.Modules.Cast<System.Diagnostics.ProcessModule>().Any(m => m.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase))) return true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Fechou durante a leitura, ou é de outra sessão.
                }
            }

        return false;
    }

    /// <summary>Papel de parede atual, para a prévia.</summary>
    public static string? Wallpaper
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            var converted = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
            return new[] { key?.GetValue("WallPaper") as string, converted }.FirstOrDefault(f => !string.IsNullOrEmpty(f) && File.Exists(f));
        }
    }

    internal static HashSet<string> RunningProcesses()
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in GlassCatalog.Processes)
        {
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
            if (processes.Length > 0) found.Add(name);
            foreach (var process in processes) process.Dispose();
        }

        return found;
    }

    /// <summary>Travamentos do Explorador que o Windows atribuiu a um componente do efeito.</summary>
    internal static int ExplorerCrashes(DateTime sinceUtc)
    {
        try
        {
            var query = new EventLogQuery("Application", PathType.LogName,
                FormattableString.Invariant($"*[System[Provider[@Name='Application Error'] and (EventID=1000) and TimeCreated[@SystemTime>'{sinceUtc:yyyy-MM-ddTHH:mm:ss.fffZ}']]]"));
            using var reader = new EventLogReader(query);
            var count = 0;
            while (reader.ReadEvent() is { } record)
                using (record)
                {
                    var values = record.Properties.Select(p => p.Value as string ?? "").ToList();
                    if (values.Contains("explorer.exe", StringComparer.OrdinalIgnoreCase) && values.Any(IsOurs)) count++;
                }

            return count;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            LocalLog.Error("Leitura de falhas do Explorador.", e);
            return 0;
        }

        static bool IsOurs(string value) => value.EndsWith("windhawk.dll", StringComparison.OrdinalIgnoreCase) || GlassCatalog.Modules.Any(m => value.Contains(m.Id, StringComparison.OrdinalIgnoreCase));
    }

    private static int? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Personalize);
        return key?.GetValue(name) as int?;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial nint SendMessageTimeout(nint window, uint message, nint wide, nint text, uint flags, uint timeout, out nint result);
}
