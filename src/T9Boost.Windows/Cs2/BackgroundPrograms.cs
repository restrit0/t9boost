using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.Cs2;
using T9Boost.Core.Files;

namespace T9Boost.Windows.Cs2;

/// <param name="GpuPercent">Nulo quando o Windows não informou.</param>
public sealed record BackgroundProgram(string Name, string Path, string Reason, double CpuPercent, double? GpuPercent, long Memory, bool CanReopen);

/// <summary>
/// Programas abertos que dividem o computador com o jogo. Só age sobre os que o usuário autorizou, e de dois jeitos: prioridade abaixo do
/// normal, ou o mesmo pedido de fechar do X da janela. Nada é suspenso nem encerrado à força.
/// </summary>
public sealed partial class BackgroundPrograms(ProcessProbe processes)
{
    private const uint Normal = 0x20, BelowNormal = 0x4000;

    /// <summary>Observa por alguns segundos, para o uso ser o de agora.</summary>
    public async Task<IReadOnlyList<BackgroundProgram>> ReadAsync(TimeSpan duration, CancellationToken cancellation = default)
    {
        var probe = new ProcessProbe(); // O compartilhado mede desde a consulta anterior de outra página.
        using var gpu = new GpuUsage();
        probe.Read();
        await Task.Delay(duration, cancellation).ConfigureAwait(false);
        var usage = probe.Read();
        var byProcess = gpu.Read();
        var paths = processes.RunningProcesses().Where(p => p.Path is not null).ToLookup(p => p.Path!, p => p.Id, PathGuard.Comparer);
        var protectedDirectories = Protected();
        return [.. usage.Where(u => u.Path is not null).Select(u => (Usage: u, Reason: BackgroundCatalog.ReasonFor(u.Path!, u.HasWindow, protectedDirectories))).Where(u => u.Reason is not null)
            .Select(u => new BackgroundProgram(u.Usage.Name, u.Usage.Path!, u.Reason!, u.Usage.CpuPercent, byProcess is null ? null : paths[u.Usage.Path!].Sum(id => byProcess.GetValueOrDefault(id)), u.Usage.PrivateBytes, CanReopen(u.Usage.Path!)))
            .OrderByDescending(p => p.CpuPercent + (p.GpuPercent ?? 0)).ThenByDescending(p => p.Memory)];
    }

    /// <summary>Aplicativos da Microsoft Store não abrem pelo arquivo: fechar um deles seria não conseguir devolvê-lo.</summary>
    public static bool CanReopen(string path) => !PathGuard.IsInside(path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"));

    /// <param name="starting">Recebe cada mudança para ser gravada na hora: a de prioridade antes de acontecer, e o fechamento assim que confirmado.</param>
    public async Task<IReadOnlyList<string>> PrepareAsync(IReadOnlyList<BackgroundChoice> choices, Action<SessionProgram> starting, TimeSpan patience, CancellationToken cancellation)
    {
        List<string> notes = [];
        var protectedDirectories = Protected();
        foreach (var choice in choices)
        {
            var running = processes.RunningProcesses().Where(p => p.Path is not null && PathGuard.Comparer.Equals(p.Path, choice.Path)).ToList();
            // A escolha pode ser antiga: a regra é conferida de novo na hora.
            if (running.Count == 0 || BackgroundCatalog.ReasonFor(choice.Path, true, protectedDirectories) is null) continue;
            if (choice.Action == BackgroundAction.Close && CanReopen(choice.Path))
            {
                if (Shell.RequestClose(choice.Path) == 0)
                {
                    notes.Add($"{choice.Name} não tem janela aberta e continuou como estava.");
                    continue;
                }

                var clock = Stopwatch.StartNew();
                bool open;
                while ((open = processes.RunningProcesses().Any(p => PathGuard.Comparer.Equals(p.Path, choice.Path))) && clock.Elapsed < patience) await Task.Delay(250, cancellation).ConfigureAwait(false);
                if (open) notes.Add($"{choice.Name} não fechou. Pode haver algo não salvo, ou ele continua na bandeja.");
                else starting(new(choice.Path, 0, 0, 0));
                continue;
            }

            foreach (var process in running) Lower(process.Id, choice.Path, starting);
        }

        return notes;
    }

    /// <summary>Devolve a prioridade e reabre o que foi fechado. O que o usuário já mudou ou reabriu fica como está.</summary>
    public void Restore(IReadOnlyList<SessionProgram> programs)
    {
        var running = processes.RunningProcesses();
        foreach (var program in programs)
        {
            if (program.ProcessId == 0)
            {
                if (running.Any(p => PathGuard.Comparer.Equals(p.Path, program.Path)) || !File.Exists(program.Path)) continue;
                try
                {
                    using var started = Process.Start(new ProcessStartInfo(program.Path) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized, WorkingDirectory = Path.GetDirectoryName(program.Path) });
                }
                catch (Exception e) when (e is Win32Exception or FileNotFoundException)
                {
                    LocalLog.Warn($"Não foi possível reabrir {Path.GetFileName(program.Path)}: {e.Message}");
                }

                continue;
            }

            using var process = Open((uint)program.ProcessId, program.Path, program.Created);
            if (process is not null && GetPriorityClass(process) == BelowNormal) SetPriorityClass(process, program.Priority);
        }
    }

    internal static uint? PriorityOf(int id)
    {
        using var process = Native.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)id);
        return process.IsInvalid ? null : GetPriorityClass(process);
    }

    private static void Lower(uint id, string path, Action<SessionProgram> starting)
    {
        using var process = Open(id, path, null);
        // Só o que está no normal: alguns programas, como os navegadores, já cuidam da prioridade das próprias partes.
        if (process is null || GetPriorityClass(process) != Normal || !GetProcessTimes(process, out var created, out _, out _, out _)) return;
        starting(new(path, (int)id, created, Normal));
        if (!SetPriorityClass(process, BelowNormal)) LocalLog.Warn($"Prioridade de {Path.GetFileName(path)}: erro {Marshal.GetLastPInvokeError()}.");
    }

    /// <summary>Números de processo são reaproveitados: o caminho e o instante de criação provam que ainda é o mesmo.</summary>
    private static Microsoft.Win32.SafeHandles.SafeProcessHandle? Open(uint id, string path, long? created)
    {
        var process = Native.OpenProcess(0x1000 | 0x0200 /* PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_INFORMATION */, false, id);
        if (!process.IsInvalid && PathGuard.Comparer.Equals(ProcessProbe.PathOf(id), path) && (created is null || GetProcessTimes(process, out var now, out _, out _, out _) && now == created)) return process;
        process.Dispose();
        return null;
    }

    private static string[] Protected() => [.. new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), GameProbe.SteamDirectory, AppContext.BaseDirectory }.OfType<string>()];

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetPriorityClass(Microsoft.Win32.SafeHandles.SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(Microsoft.Win32.SafeHandles.SafeProcessHandle process, uint priority);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(Microsoft.Win32.SafeHandles.SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
}

/// <summary>Uso da placa de vídeo por processo, pelo mesmo contador do Gerenciador de Tarefas.</summary>
internal sealed unsafe class GpuUsage : IDisposable
{
    private readonly nint _query, _counter;

    public GpuUsage()
    {
        if (Native.PdhOpenQuery(0, 0, out _query) != 0 || Native.PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out _counter) != 0) _counter = 0;
        else _ = Native.PdhCollectQueryData(_query);
    }

    /// <returns>Nulo quando o Windows não oferece o contador.</returns>
    public Dictionary<uint, double>? Read()
    {
        if (_counter == 0 || Native.PdhCollectQueryData(_query) != 0) return null;
        uint size = 0;
        _ = GameSignals.PdhGetFormattedCounterArray(_counter, 0x200 /* PDH_FMT_DOUBLE */, ref size, out _, null);
        if (size is 0 or > 16 << 20) return null;
        var buffer = new byte[size];
        var usage = new Dictionary<uint, double>();
        fixed (byte* items = buffer)
        {
            if (GameSignals.PdhGetFormattedCounterArray(_counter, 0x200, ref size, out var count, items) != 0) return null;
            for (var i = 0; i < count; i++)
            {
                // Nome no formato "pid_1234_luid_...".
                var name = new string(*(char**)(items + i * 24)).Split('_');
                if (*(uint*)(items + i * 24 + 8) <= 1 && name is ["pid", var id, ..] && uint.TryParse(id, out var process)) usage[process] = usage.GetValueOrDefault(process) + *(double*)(items + i * 24 + 16);
            }
        }

        return usage;
    }

    public void Dispose()
    {
        if (_query != 0) _ = Native.PdhCloseQuery(_query);
    }
}
