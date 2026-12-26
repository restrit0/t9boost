using static T9Boost.Windows.Desktop.WinRt;

namespace T9Boost.Windows.Desktop;

public enum RadioKind
{
    WiFi = 1,
    Bluetooth = 3,
}

/// <param name="Changeable">Falso quando a política do computador ou o modo avião por hardware impede a troca.</param>
public sealed record RadioReading(bool IsOn, bool Changeable);

/// <summary>Liga e desliga o Wi-Fi e o Bluetooth pela interface oficial do Windows (Windows.Devices.Radios). Use fora da linha da interface.</summary>
public static unsafe class WirelessRadios
{
    private const int On = 1, Off = 2, Disabled = 3, Allowed = 1;
    private static readonly Guid Statics = new("5fb6a12e-67cb-46ae-aae9-65919f86eff4");

    /// <summary>Só os rádios que existem neste computador.</summary>
    public static IReadOnlyDictionary<RadioKind, RadioReading> Read()
    {
        var found = new Dictionary<RadioKind, RadioReading>();
        Visit((radio, kind) =>
        {
            int state = 0;
            if (Get((void*)radio, 9, &state) >= 0 && state is On or Off or Disabled) found[kind] = new((found.TryGetValue(kind, out var other) && other.IsOn) || state == On, state != Disabled);
        });
        return found;
    }

    /// <summary>Verdadeiro somente quando a releitura confirma a mudança.</summary>
    public static bool Set(RadioKind kind, bool on)
    {
        if (!RequestAccess()) return false;
        Visit((radio, found) =>
        {
            if (found != kind) return;
            void* operation = null;
            if (((delegate* unmanaged<void*, int, void**, int>)(*(void***)radio)[6])((void*)radio, on ? On : Off, &operation) >= 0) Wait(operation);
            Release(operation);
        });
        return Read().TryGetValue(kind, out var now) && now.IsOn == on;
    }

    private static bool RequestAccess()
    {
        var factory = Factory("Windows.Devices.Radios.Radio", Statics);
        if (factory is null) return false;
        void* operation = null;
        var answer = 0;
        var allowed = Get(factory, 9, &operation) >= 0 && Wait(operation) && Get(operation, 8, &answer) >= 0 && answer == Allowed;
        Release(operation);
        Release(factory);
        return allowed;
    }

    private static void Visit(Action<nint, RadioKind> visit)
    {
        var factory = Factory("Windows.Devices.Radios.Radio", Statics);
        if (factory is null) return;
        var radios = Await(factory, 6);
        Release(factory);
        if (radios is null) return;
        uint count = 0;
        _ = Get(radios, 7, &count);
        for (uint i = 0; i < count; i++)
        {
            void* radio = null;
            if (((delegate* unmanaged<void*, uint, void**, int>)(*(void***)radios)[6])(radios, i, &radio) < 0) continue;
            var kind = 0;
            if (Get(radio, 11, &kind) >= 0 && Enum.IsDefined((RadioKind)kind)) visit((nint)radio, (RadioKind)kind);
            Release(radio);
        }

        Release(radios);
    }
}
