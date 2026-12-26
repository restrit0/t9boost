using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace T9Boost.Windows.Desktop;

public enum SessionEnd
{
    Sleep,
    SignOut,
    Restart,
    ShutDown,
}

/// <summary>Bateria, nulo em computador de mesa.</summary>
public sealed record BatteryReading(int Percent, bool IsCharging);

/// <summary>Ações do Windows que a barra superior, a central de controle, a pesquisa e os cantos usam, sempre pelos caminhos oficiais.</summary>
public static unsafe partial class SystemActions
{
    private const ushort Windows = 0x5B, Tab = 0x09, Shift = 0x10, Control = 0x11, Alt = 0x12;

    public static bool Lock() => LockWorkStation() != 0;

    /// <summary>A Visão de Tarefas do Windows: janelas ao vivo e áreas de trabalho virtuais.</summary>
    public static bool ShowTaskView() => Press(Windows, Tab);
    public static bool ToggleDesktop() => Press(Windows, 'D');
    public static bool ShowNotifications() => Press(Windows, 'N');

    /// <summary>A ferramenta de captura do Windows, com a seleção da área.</summary>
    public static bool Snip() => Press(Windows, Shift, 'S');

    /// <summary>Falso quando nenhum protetor de tela está escolhido no Windows.</summary>
    public static bool StartScreenSaver()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        if (key?.GetValue("SCRNSAVE.EXE") is not string file || !File.Exists(file)) return false;
        const uint systemCommand = 0x112;
        const nint screenSaver = 0xF140;
        return PostMessage(GetShellWindow(), systemCommand, screenSaver, 0) != 0;
    }

    public static BatteryReading? Battery()
    {
        const byte none = 128, unknown = 255;
        return Native.GetSystemPowerStatus(out var status) && status.BatteryFlag is not unknown && (status.BatteryFlag & none) == 0 && status.BatteryPercent <= 100 ? new(status.BatteryPercent, status.AcLine == 1) : null;
    }

    /// <summary>
    /// Suspender, sair, reiniciar ou desligar como no menu Iniciar. Nunca força o fechamento: um programa com trabalho não salvo pode
    /// perguntar e até impedir.
    /// </summary>
    public static bool End(SessionEnd kind)
    {
        if (kind == SessionEnd.Sleep) return SetSuspendState(0, 0, 0) != 0;
        const uint signOut = 0, powerOff = 8, restart = 2, planned = 0x80000000;
        if (kind == SessionEnd.SignOut) return ExitWindowsEx(signOut, planned) != 0;
        return AllowShutdown() && ExitWindowsEx(kind == SessionEnd.Restart ? restart : powerOff, planned) != 0;
    }

    /// <summary>Digita um atalho do Windows. Recusa se alguma tecla modificadora estiver pressionada, para não virar outro atalho.</summary>
    private static bool Press(params ReadOnlySpan<int> keys)
    {
        foreach (var modifier in new[] { Shift, Control, Alt, Windows }) if (GetAsyncKeyState(modifier) < 0) return false;
        const uint keyboard = 1, up = 2;
        var inputs = stackalloc Input[keys.Length * 2];
        for (var i = 0; i < keys.Length; i++)
        {
            inputs[i] = new() { Type = keyboard, Key = (ushort)keys[i] };
            inputs[(keys.Length * 2) - 1 - i] = new() { Type = keyboard, Key = (ushort)keys[i], Flags = up };
        }

        return SendInput((uint)keys.Length * 2, inputs, sizeof(Input)) == keys.Length * 2;
    }

    /// <summary>O Windows exige que o programa peça, a cada vez, o direito de desligar que todo usuário já tem.</summary>
    private static bool AllowShutdown()
    {
        const uint adjust = 0x20, query = 8, enabled = 2;
        using var process = Process.GetCurrentProcess();
        if (OpenProcessToken(process.Handle, adjust | query, out var token) == 0) return false;
        try
        {
            var privilege = new Privilege { Count = 1, Attributes = enabled };
            return LookupPrivilegeValue(null, "SeShutdownPrivilege", &privilege.Id) != 0 && AdjustTokenPrivileges(token, 0, &privilege, 0, 0, 0) != 0 && Marshal.GetLastPInvokeError() == 0;
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Privilege
    {
        public uint Count;
        public long Id;
        public uint Attributes;
    }

    /// <summary>INPUT de 64 bits com KEYBDINPUT.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [LibraryImport("user32.dll")]
    private static partial int LockWorkStation();

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll")]
    private static partial int ExitWindowsEx(uint flags, uint reason);

    [LibraryImport("powrprof.dll")]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte disableWake);

    [LibraryImport("advapi32.dll")]
    private static partial int OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int LookupPrivilegeValue(string? system, string name, long* id);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    private static partial int AdjustTokenPrivileges(nint token, int disableAll, Privilege* privilege, uint length, nint previous, nint needed);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
