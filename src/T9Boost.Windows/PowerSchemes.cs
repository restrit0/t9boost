using System.ComponentModel;
using System.Runtime.InteropServices;
using T9Boost.Core.CpuBoost;

namespace T9Boost.Windows;

/// <summary>Prende a linha atual a um processador lógico durante um teste.</summary>
public static class CpuAffinity
{
    public static void Pin(int? processor) =>
        _ = Native.SetThreadAffinityMask(Native.GetCurrentThread(), processor is { } p and < 64 ? (nuint)1 << p : Environment.ProcessorCount >= 64 ? nuint.MaxValue : ((nuint)1 << Environment.ProcessorCount) - 1);
}

/// <summary>
/// Planos de energia pela API documentada do Windows (powrprof). O T9Boost nunca muda os planos existentes: trabalha em uma cópia
/// própria do plano em uso, que pode ser apagada sem deixar rastro.
/// </summary>
public sealed unsafe class WindowsPowerSchemes : IPowerSchemes
{
    private const uint AccessScheme = 16; // ACCESS_SCHEME
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");

    private static Guid IdOf(PowerSetting setting) => new(setting switch
    {
        PowerSetting.MinimumState => "893dee8e-2bef-41e0-89c6-b55d0929964c",
        PowerSetting.MaximumState => "bc5038f7-23e0-4960-96da-33abaf5935ec",
        PowerSetting.BoostMode => "be337238-0d82-4146-a960-4f3749d470c7",
        PowerSetting.EnergyPreference => "36687f9e-e3a5-4dbf-b1dc-15eb381c6863",
        _ => "94d3a615-a899-4ac5-ae2b-e4d8f634367f",
    });

    public Guid Active()
    {
        Check(Native.PowerGetActiveScheme(0, out var pointer), "ler o plano em uso");
        var id = Marshal.PtrToStructure<Guid>(pointer);
        Native.LocalFree(pointer);
        return id;
    }

    public bool Exists(Guid scheme)
    {
        for (uint i = 0; ; i++)
        {
            Guid found;
            uint size = 16;
            if (Native.PowerEnumerate(0, 0, 0, AccessScheme, i, (byte*)&found, ref size) != 0) return false;
            if (found == scheme) return true;
        }
    }

    public string? Name(Guid scheme)
    {
        uint size = 1024;
        var buffer = stackalloc char[512];
        return Native.PowerReadFriendlyName(0, scheme, 0, 0, buffer, ref size) == 0 ? Native.Text(buffer) : null;
    }

    /// <summary>Valor na tomada e na bateria. Nulo quando este Windows não tem a configuração.</summary>
    public PowerValue Read(Guid scheme, PowerSetting setting) => new(
        Native.PowerReadACValueIndex(0, scheme, Processor, IdOf(setting), out var plugged) == 0 ? plugged : null,
        Native.PowerReadDCValueIndex(0, scheme, Processor, IdOf(setting), out var battery) == 0 ? battery : null);

    public void Copy(Guid source, Guid destination, string name)
    {
        var pointer = &destination;
        Check(Native.PowerDuplicateScheme(0, source, ref pointer), "criar o plano");
        Rename(destination, name);
    }

    public void Rename(Guid scheme, string name)
    {
        Check(Native.PowerWriteFriendlyName(0, scheme, 0, 0, name, (uint)(name.Length + 1) * 2), "nomear o plano");
        const string description = "Criado pelo T9Boost. Use CPU Boost > Restaurar para voltar ao plano anterior.";
        _ = Native.PowerWriteDescription(0, scheme, 0, 0, description, (uint)(description.Length + 1) * 2);
    }

    public void Write(Guid scheme, PowerSetting setting, PowerValue value)
    {
        if (value.Plugged is { } plugged) Check(Native.PowerWriteACValueIndex(0, scheme, Processor, IdOf(setting), plugged), "ajustar o plano");
        if (value.Battery is { } battery) Check(Native.PowerWriteDCValueIndex(0, scheme, Processor, IdOf(setting), battery), "ajustar o plano");
    }

    /// <summary>Também necessário depois de mudar o plano em uso: é quando o Windows aplica os valores novos.</summary>
    public void Activate(Guid scheme) => Check(Native.PowerSetActiveScheme(0, scheme), "ativar o plano");

    public void Delete(Guid scheme) => Check(Native.PowerDeleteScheme(0, scheme), "apagar o plano");

    private static void Check(uint result, string action)
    {
        if (result != 0) throw new InvalidOperationException($"O Windows não permitiu {action}: {new Win32Exception((int)result).Message}", new Win32Exception((int)result));
    }
}

public static class LoadedClock
{
    /// <summary>
    /// Frequência que um processador lógico alcança em uso total, medida durante um segundo com a carga presa nele. Mostra o efeito real
    /// de um perfil, e não só o valor gravado. Nulo quando o Windows não informa.
    /// </summary>
    public static async Task<double?> MeasureAsync(CancellationToken cancellation)
    {
        const int processor = 0;
        if (LiveMonitor.NominalMhz is not { } nominal || Native.PdhOpenQuery(0, 0, out var query) != 0) return null;
        try
        {
            if (Native.PdhAddEnglishCounter(query, $@"\Processor Information(0,{processor})\% Processor Performance", 0, out var counter) != 0) return null;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var running = new CpuLoad(CpuAffinity.Pin).RunAsync(1, LoadShape.Pinned, TimeSpan.FromSeconds(5), stop.Token);
            await Task.Delay(400, cancellation).ConfigureAwait(false); // A frequência leva um instante para subir.
            _ = Native.PdhCollectQueryData(query);
            await Task.Delay(1000, cancellation).ConfigureAwait(false);
            var value = Native.PdhCollectQueryData(query) == 0 ? LiveMonitor.Counter(counter) : null;
            await stop.CancelAsync().ConfigureAwait(false);
            await running.ConfigureAwait(false);
            return value is > 0 ? nominal * value / 100 : null;
        }
        finally
        {
            _ = Native.PdhCloseQuery(query);
        }
    }
}
