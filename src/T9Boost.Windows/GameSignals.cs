using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Games;

namespace T9Boost.Windows;

/// <summary>Sinais do Windows que ajudam a reconhecer jogos. Nada aqui abre a memória ou os arquivos do programa.</summary>
internal sealed unsafe partial class GameSignals : IDisposable
{
    private const string StoreKey = @"System\GameConfigStore\Children";
    private HashSet<string> _registered = [];
    private long _registeredStamp;
    private uint _watched;
    private nint _query, _counter;

    /// <summary>Executáveis que o próprio Windows reconhece como jogo, a lista usada pelo Modo de Jogo e pela Barra de Jogos.</summary>
    public IReadOnlySet<string> Registered()
    {
        if (_registeredStamp != 0 && Stopwatch.GetElapsedTime(_registeredStamp) < TimeSpan.FromSeconds(30)) return _registered;
        _registeredStamp = Stopwatch.GetTimestamp();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var store = Registry.CurrentUser.OpenSubKey(StoreKey);
            foreach (var name in store?.GetSubKeyNames() ?? [])
            {
                using var game = store!.OpenSubKey(name);
                if (game?.GetValue("MatchedExeFullPath") is string { Length: > 0 } path) found.Add(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LocalLog.Warn($"Lista de jogos do Windows: {e.Message}");
        }

        return _registered = found;
    }

    public static uint ForegroundProcess() => Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var id) != 0 ? id : 0;

    /// <summary>A janela em primeiro plano ocupa o monitor inteiro, inclusive a área da barra de tarefas.</summary>
    public static bool ForegroundCoversMonitor() => CoversMonitor(Native.GetForegroundWindow());

    internal static bool CoversMonitor(nint window)
    {
        if (window == 0 || !GetWindowRect(window, out var w)) return false;
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        return GetMonitorInfo(MonitorFromWindow(window, 2 /* mais próximo */), ref info) && w.Left <= info.Monitor.Left && w.Top <= info.Monitor.Top && w.Right >= info.Monitor.Right && w.Bottom >= info.Monitor.Bottom;
    }

    /// <summary>Uso do motor 3D pelo processo desde a consulta anterior. A primeira consulta de cada processo é nula.</summary>
    public double? GpuPercent(uint process)
    {
        if (process != _watched)
        {
            Release();
            _watched = process;
            if (Native.PdhOpenQuery(0, 0, out _query) != 0 || Native.PdhAddEnglishCounter(_query, $@"\GPU Engine(pid_{process}_*engtype_3D)\Utilization Percentage", 0, out _counter) != 0) _counter = 0;
            if (_counter != 0) _ = Native.PdhCollectQueryData(_query);
            return null;
        }

        if (_counter == 0 || Native.PdhCollectQueryData(_query) != 0) return null;
        uint size = 0;
        _ = PdhGetFormattedCounterArray(_counter, 0x200 /* PDH_FMT_DOUBLE */, ref size, out _, null);
        if (size == 0 || size > 1 << 20) return null;
        var buffer = new byte[size];
        fixed (byte* items = buffer)
        {
            if (PdhGetFormattedCounterArray(_counter, 0x200, ref size, out var count, items) != 0) return null;
            double total = 0;
            // PDH_FMT_COUNTERVALUE_ITEM_W: ponteiro do nome e o valor (situação, alinhamento e double).
            for (var i = 0; i < count; i++)
                if (*(uint*)(items + i * 24 + 8) <= 1) total += *(double*)(items + i * 24 + 16);
            return Math.Min(100, total);
        }
    }

    /// <summary>Nome que o desenvolvedor deu ao programa ou, sem isso, o do arquivo.</summary>
    public static string NameOf(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            // Motores deixam o próprio nome em jogos sem identificação.
            foreach (var name in new[] { info.ProductName?.Trim(), info.FileDescription?.Trim() })
                if (name is { Length: > 1 and <= 60 } && !name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase) && !name.Contains("Unreal Engine", StringComparison.OrdinalIgnoreCase) && !name.Equals("BootstrapPackagedGame", StringComparison.OrdinalIgnoreCase)) return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Fica o nome do arquivo.
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    public void Dispose() => Release();

    private void Release()
    {
        if (_query != 0) _ = Native.PdhCloseQuery(_query);
        (_query, _counter, _watched) = (0, 0, 0);
    }

    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }

    private struct MonitorInfo
    {
        public uint Size;
        public Bounds Monitor, Work;
        public uint Flags;
    }

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    internal static partial uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, byte* items);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Bounds bounds);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
