using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Windows.Glass;

namespace T9Boost.Windows.Desktop;

public enum LocationState
{
    Found,

    /// <summary>A localização do Windows está desligada, ou o usuário disse não.</summary>
    Denied,

    /// <summary>Permitida, mas o Windows não soube responder.</summary>
    Unavailable,
}

public readonly record struct LocationReading(LocationState State, double Latitude = 0, double Longitude = 0);

/// <summary>
/// Pergunta ao Windows onde o computador está (Windows.Devices.Geolocation). Quem decide é o usuário: o próprio Windows pede a permissão, uma
/// vez, e guarda a resposta. Nada é ligado, contornado ou guardado aqui, e a posição nunca vai para o registro.
/// </summary>
public static partial class WindowsLocation
{
    private const string Locator = "Windows.Devices.Geolocation.Geolocator";
    private const int Started = 0, Completed = 1, Allowed = 1, AccessDenied = unchecked((int)0x80070005);

    // Identificadores e posições dos métodos conferidos nos cabeçalhos do SDK do Windows 10.0.26100.
    private static readonly Guid Statics = new("9a8e7571-2df5-4591-9f87-eb5fd894e9b7"), Geolocator = new("a9c3bf62-4524-4989-8aa9-de019d2e551f"), AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Use da linha da interface: o pedido de permissão do Windows precisa dela.</summary>
    public static async Task<LocationReading> ReadAsync(CancellationToken cancellation)
    {
        nint access = 0, locator = 0, position = 0;
        try
        {
            access = AskAccess();
            // O usuário pode demorar para responder ao Windows.
            if (!await FinishAsync(access, TimeSpan.FromMinutes(3), cancellation)) return new(LocationState.Unavailable);
            if (AccessOf(access) != Allowed) return new(LocationState.Denied);
            locator = Open();
            position = AskPosition(locator);
            return await FinishAsync(position, TimeSpan.FromSeconds(45), cancellation) ? PositionOf(position) : new(LocationState.Unavailable);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or TypeLoadException or NotImplementedException or TimeoutException or ArgumentException or OutOfMemoryException or FileNotFoundException)
        {
            LocalLog.Info($"Localização do Windows indisponível: 0x{e.HResult:X8}.");
            return new(e.HResult == AccessDenied ? LocationState.Denied : LocationState.Unavailable);
        }
        finally
        {
            foreach (var item in new[] { position, locator, access })
                if (item != 0) Marshal.Release(item);
        }
    }

    private static async Task<bool> FinishAsync(nint operation, TimeSpan limit, CancellationToken cancellation)
    {
        var end = DateTime.UtcNow + limit;
        try
        {
            while (StatusOf(operation) == Started)
            {
                if (DateTime.UtcNow > end)
                {
                    Cancel(operation);
                    return false;
                }

                await Task.Delay(100, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            Cancel(operation);
            throw;
        }

        if (StatusOf(operation) == Completed) return true;
        Marshal.ThrowExceptionForHR(ErrorOf(operation));
        return false;
    }

    private static unsafe nint AskAccess()
    {
        var factory = BlurEffect.Factory(Locator, Statics);
        try
        {
            nint operation;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(factory, 6))(factory, &operation));
            return operation;
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    private static unsafe int AccessOf(nint operation)
    {
        int answer;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(operation, 8))(operation, &answer));
        return answer;
    }

    private static nint Open()
    {
        var made = BlurEffect.WithText(Locator, text =>
        {
            Marshal.ThrowExceptionForHR(RoActivateInstance(text, out var created));
            return created;
        });
        return As(made, Geolocator);
    }

    /// <summary>Uma posição de até um dia atrás serve para saber a cidade, e poupa uma busca nova.</summary>
    private static unsafe nint AskPosition(nint locator)
    {
        nint operation;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, long, long, nint*, int>)Method(locator, 14))(locator, TimeSpan.TicksPerDay, 40 * TimeSpan.TicksPerSecond, &operation));
        return operation;
    }

    private static unsafe LocationReading PositionOf(nint operation)
    {
        nint position, coordinate;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(operation, 8))(operation, &position));
        try
        {
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(position, 6))(position, &coordinate));
        }
        finally
        {
            Marshal.Release(position);
        }

        try
        {
            double latitude, longitude;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, double*, int>)Method(coordinate, 6))(coordinate, &latitude));
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, double*, int>)Method(coordinate, 7))(coordinate, &longitude));
            return Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 && (latitude, longitude) != (0, 0) ? new(LocationState.Found, latitude, longitude) : new(LocationState.Unavailable);
        }
        finally
        {
            Marshal.Release(coordinate);
        }
    }

    private static int StatusOf(nint operation) => Ask(operation, 7);
    private static int ErrorOf(nint operation) => Ask(operation, 8);

    private static unsafe int Ask(nint operation, int method)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(operation, in AsyncInfo, out var info));
        try
        {
            int answer;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, int*, int>)Method(info, method))(info, &answer));
            return answer;
        }
        finally
        {
            Marshal.Release(info);
        }
    }

    private static unsafe void Cancel(nint operation)
    {
        if (Marshal.QueryInterface(operation, in AsyncInfo, out var info) < 0) return;
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)Method(info, 9))(info);
        Marshal.Release(info);
    }

    private static nint As(nint item, Guid id)
    {
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(item, in id, out var found));
            return found;
        }
        finally
        {
            Marshal.Release(item);
        }
    }

    private static unsafe void* Method(nint item, int index) => (*(void***)item)[index];

    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint type, out nint instance);
}
