using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Diagnostics;

namespace T9Boost.Windows;

/// <summary>Consumo por aplicativo. Uma única chamada ao sistema lê todos os processos, sem abrir cada um deles.</summary>
public sealed unsafe class ProcessProbe
{
    private readonly record struct Sample(uint Id, uint Parent, string Image, long Created, long CpuTime, long PrivateWorkingSet);

    private readonly ConcurrentDictionary<(uint Id, long Created), (string Name, string? Path)> _identities = new();
    private Dictionary<(uint, long), long> _previous = [];
    private long _previousStamp;

    /// <summary>A CPU é a média desde a chamada anterior; na primeira chamada vem zerada.</summary>
    public IReadOnlyList<AppUsage> Read()
    {
        var samples = Snapshot();
        var now = Stopwatch.GetTimestamp();
        var elapsed = _previousStamp == 0 ? 0 : Stopwatch.GetElapsedTime(_previousStamp, now).Ticks * (double)Environment.ProcessorCount;
        var withWindow = WindowOwners();
        var current = samples.ToDictionary(s => (s.Id, s.Created), s => s.CpuTime);
        var result = samples.Where(s => s.Id > 4).Select(s =>
        {
            var identity = _identities.GetOrAdd((s.Id, s.Created), _ => Identify(s));
            var cpu = elapsed > 0 && _previous.TryGetValue((s.Id, s.Created), out var before) ? 100.0 * (s.CpuTime - before) / elapsed : 0;
            return (identity.Name, identity.Path, s.PrivateWorkingSet, Cpu: cpu, Window: withWindow.Contains(s.Id));
        }).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AppUsage(g.Key, g.Select(p => p.Path).FirstOrDefault(p => p is not null), g.Count(), g.Sum(p => p.PrivateWorkingSet), Math.Clamp(g.Sum(p => p.Cpu), 0, 100)) { HasWindow = g.Any(p => p.Window) })
            .OrderByDescending(a => a.PrivateBytes).ToList();

        foreach (var gone in _identities.Keys.Where(k => !current.ContainsKey(k)).ToList()) _identities.TryRemove(gone, out _);
        _previous = current;
        _previousStamp = now;
        return result;
    }

    /// <summary>Caminhos dos executáveis abertos que o usuário atual pode consultar.</summary>
    public IReadOnlyList<string> RunningPaths() =>
        [.. Snapshot().Where(s => s.Id > 4).Select(s => _identities.GetOrAdd((s.Id, s.Created), _ => Identify(s)).Path).OfType<string>()];

    internal readonly record struct Running(uint Id, string Image, string? Path, long WorkingSet);

    internal IReadOnlyList<Running> RunningProcesses() =>
        [.. Snapshot().Where(s => s.Id > 4).Select(s => new Running(s.Id, s.Image, _identities.GetOrAdd((s.Id, s.Created), _ => Identify(s)).Path, s.PrivateWorkingSet))];

    internal readonly record struct Relation(uint Id, uint Parent, long Created);

    internal static IReadOnlyList<Relation> Relations() => [.. Snapshot().Select(s => new Relation(s.Id, s.Parent, s.Created))];

    internal static uint? Named(string image) => Snapshot().Where(s => s.Image.Equals(image, StringComparison.OrdinalIgnoreCase)).Select(s => (uint?)s.Id).FirstOrDefault();

    internal static TimeSpan? CpuTimeOf(uint id) => Snapshot().Where(s => s.Id == id).Select(s => (TimeSpan?)TimeSpan.FromTicks(s.CpuTime)).FirstOrDefault();

    private static (string, string?) Identify(Sample sample)
    {
        var path = PathOf(sample.Id);
        var fallback = System.IO.Path.GetFileNameWithoutExtension(sample.Image);
        if (path is null) return (fallback.Length > 0 ? fallback : $"Processo {sample.Id}", null);
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            // Descrições genéricas agrupariam programas sem relação entre si.
            return (string.IsNullOrEmpty(description) || description.Length > 60 ? fallback : description, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (fallback, path);
        }
    }

    /// <summary>Processos com uma janela principal visível.</summary>
    internal static HashSet<uint> WindowOwners()
    {
        var owners = new HashSet<uint>();
        var handle = GCHandle.Alloc(owners);
        try
        {
            Native.EnumWindows(&Visit, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return owners;

        [UnmanagedCallersOnly]
        static int Visit(nint window, nint state)
        {
            if (Native.IsWindowVisible(window) && Native.GetWindow(window, 4 /* GW_OWNER */) == 0 && Native.GetWindowThreadProcessId(window, out var id) != 0)
                ((HashSet<uint>)GCHandle.FromIntPtr(state).Target!).Add(id);
            return 1;
        }
    }

    internal static string? PathOf(uint id)
    {
        using var process = Native.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, id);
        if (process.IsInvalid) return null;
        var buffer = stackalloc char[1024];
        uint length = 1024;
        return Native.QueryFullProcessImageName(process, 0, buffer, ref length) ? new string(buffer, 0, (int)length) : null;
    }

    private static List<Sample> Snapshot()
    {
        // SYSTEM_PROCESS_INFORMATION, x64.
        const int workingSetPrivate = 8, created = 32, user = 40, kernel = 48, nameLength = 56, nameBuffer = 64, processId = 80, parentId = 88;
        var size = 1024u * 1024;
        while (true)
        {
            var buffer = new byte[size];
            fixed (byte* start = buffer)
            {
                var status = Native.NtQuerySystemInformation(5, start, size, out var needed);
                if (status == unchecked((int)0xC0000004)) // Buffer pequeno
                {
                    size = Math.Max(size * 2, needed + 65536);
                    continue;
                }

                if (status != 0) return [];
                var result = new List<Sample>(256);
                for (var entry = start; ; entry += *(uint*)entry)
                {
                    var length = *(ushort*)(entry + nameLength);
                    var name = length == 0 ? "" : new string(*(char**)(entry + nameBuffer), 0, length / 2);
                    result.Add(new((uint)*(nint*)(entry + processId), (uint)*(nint*)(entry + parentId), name, *(long*)(entry + created), *(long*)(entry + user) + *(long*)(entry + kernel), *(long*)(entry + workingSetPrivate)));
                    if (*(uint*)entry == 0) return result;
                }
            }
        }
    }
}
