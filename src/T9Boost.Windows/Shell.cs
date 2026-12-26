using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Windows;

/// <summary>Integração com o Windows: abrir arquivos e páginas de configuração, inicialização automática e fechamento de aplicativos.</summary>
public static partial class Shell
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "T9Boost";

    /// <summary>Páginas oficiais de terceiros que o T9Boost pode abrir, comparadas por inteiro.</summary>
    private static readonly string[] OfficialPages = ["https://pawnio.eu/", "https://windhawk.net/", "https://open-meteo.com/", Core.CpuBoost.BiosGuide.RyzenMaster, Core.CpuBoost.BiosGuide.IntelXtu];

    private static readonly string[] SystemTools = ["devmgmt.msc", "eventvwr.msc", "cleanmgr.exe", "dfrgui.exe", "perfmon.exe", "taskmgr.exe"];

    public static bool OpenFile(string path) => Path.Exists(path) && Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static bool ShowInFolder(string path) =>
        Path.Exists(path) && !path.Contains('"') && Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\""));

    /// <summary>Abre uma página de Configurações, uma ferramenta oficial da lista o repositório do T9Boost ou uma página oficial da lista. Qualquer outro destino é recusado.</summary>
    public static bool OpenTool(string target)
    {
        if (target.StartsWith("ms-settings:", StringComparison.Ordinal) || target.StartsWith("https://github.com/restrit0/t9boost", StringComparison.Ordinal) || OfficialPages.Contains(target))
            return Start(new ProcessStartInfo(target) { UseShellExecute = true });
        return SystemTools.Contains(target) && Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, target)) { UseShellExecute = true });
    }

    /// <summary>Abre no navegador padrão um endereço que o próprio usuário digitou ou escolheu. Só http e https, sem usuário e senha embutidos.</summary>
    public static bool OpenSite(Uri site) => site is { IsAbsoluteUri: true, Scheme: "https" or "http", UserInfo: "" } && Start(new ProcessStartInfo(site.AbsoluteUri) { UseShellExecute = true });

    /// <summary>Abre um aplicativo da lista do menu Iniciar.</summary>
    public static bool OpenApp(Desktop.InstalledApp app) => Start(new ProcessStartInfo(app.Address) { UseShellExecute = true });

    /// <summary>O T9Boost está na lista de inicialização, ativo ou desativado no Gerenciador de Tarefas.</summary>
    public static bool IsStartupRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
    }

    public static bool StartsWithWindows
    {
        get
        {
            if (!IsStartupRegistered) return false;
            using var state = Registry.CurrentUser.OpenSubKey(SystemProbe.ApprovedKey + "Run");
            return state?.GetValue(RunName) is not byte[] { Length: > 0 } mark || (mark[0] & 1) == 0;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" --bandeja");
            else key.DeleteValue(RunName, throwOnMissingValue: false);
            // Sem isto, a marca de desativado do Gerenciador de Tarefas continuaria valendo.
            using var state = Registry.CurrentUser.OpenSubKey(SystemProbe.ApprovedKey + "Run", writable: true);
            state?.DeleteValue(RunName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// Pede que as janelas de um aplicativo se fechem, como clicar no X. O aplicativo pode perguntar sobre trabalhos não salvos
    /// e até recusar. Nunca encerra processos à força. Retorna quantas janelas receberam o pedido.
    /// </summary>
    public static int RequestClose(string executablePath)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (PathGuard.IsInside(executablePath, windows)) return 0;
        var requested = 0;
        foreach (var id in ProcessProbe.WindowOwners())
        {
            // O nome não basta: outro programa pode ter um executável com o mesmo nome.
            if (!PathGuard.Comparer.Equals(ProcessProbe.PathOf(id), executablePath)) continue;
            try
            {
                using var process = Process.GetProcessById((int)id);
                if (process.CloseMainWindow()) requested++;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                // Terminou por conta própria.
            }
        }

        return requested;
    }

    public static bool IsProcessRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static bool Start(ProcessStartInfo info)
    {
        try
        {
            using var process = Process.Start(info);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or COMException)
        {
            LocalLog.Warn($"Não foi possível abrir {info.FileName}: {e.Message}");
            return false;
        }
    }
}
