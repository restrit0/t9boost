using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace T9Boost.Windows.Glass;

/// <summary>
/// Descrição de um desfoque gaussiano do Direct2D para o compositor do Windows, com a intensidade escolhida. O compositor só lê estes dados e
/// faz a conta na placa de vídeo. São as interfaces públicas de windows.graphics.effects.interop.h, escritas à mão porque o projeto não
/// inclui a projeção do WinRT.
/// </summary>
internal static unsafe partial class BlurEffect
{
    private const int NoInterface = unchecked((int)0x80004002), InvalidArgument = unchecked((int)0x80070057), InvalidPointer = unchecked((int)0x80004003);

    private static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046"), Inspectable = new("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90"), Agile = new("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"),
        Effect = new("cb51c0ce-8fe6-4636-b202-861faa07d8f3"), EffectSource = new("2d8f9ddc-4339-4eb9-9216-f9deb75658a2"), Interop = new("2fc57384-a068-44d7-a331-30982fcf7177"),
        GaussianBlur = new("1feb6d69-2fe6-4ac9-8c58-1d7f93e7a6a5"), Values = new("629bdbc8-d932-4ff4-96b9-8d96c5c1e858"), Value = new("4bd682dd-7554-40e9-9a9b-82654ede7e62");

    private static readonly void** EffectTable = Table(
        (delegate* unmanaged<Item*, Guid*, void**, int>)&Query, (delegate* unmanaged<Item*, uint>)&Add, (delegate* unmanaged<Item*, uint>)&Drop,
        (delegate* unmanaged<Item*, uint*, Guid**, int>)&GetIds, (delegate* unmanaged<Item*, nint*, int>)&GetClass, (delegate* unmanaged<Item*, int*, int>)&GetTrust,
        (delegate* unmanaged<Item*, nint*, int>)&GetName, (delegate* unmanaged<Item*, nint, int>)&PutName);

    private static readonly void** InteropTable = Table(
        (delegate* unmanaged<void*, Guid*, void**, int>)&InteropQuery, (delegate* unmanaged<void*, uint>)&InteropAdd, (delegate* unmanaged<void*, uint>)&InteropDrop,
        (delegate* unmanaged<void*, Guid*, int>)&GetEffectId, (delegate* unmanaged<void*, char*, uint*, int*, int>)&GetMapping, (delegate* unmanaged<void*, uint*, int>)&GetPropertyCount,
        (delegate* unmanaged<void*, uint, nint*, int>)&GetProperty, (delegate* unmanaged<void*, uint, nint*, int>)&GetSource, (delegate* unmanaged<void*, uint*, int>)&GetSourceCount);

    /// <summary>Um objeto COM com duas interfaces. A segunda começa no segundo campo.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Item
    {
        public void** Effect, Interop;
        public int References;
        public float Amount;
        public nint Source;
    }

    /// <param name="source">De onde vem a imagem, como IGraphicsEffectSource.</param>
    /// <param name="amount">Desvio padrão, a mesma medida que o módulo da barra recebe.</param>
    /// <returns>IGraphicsEffect, a ser liberado por quem chamou.</returns>
    public static nint Create(nint source, float amount)
    {
        var item = (Item*)NativeMemory.Alloc((nuint)sizeof(Item));
        *item = new() { Effect = EffectTable, Interop = InteropTable, References = 1, Amount = amount, Source = source };
        Marshal.AddRef(source);
        return (nint)item;
    }

    private static void** Table(params void*[] methods)
    {
        var table = (void**)NativeMemory.Alloc((nuint)(methods.Length * sizeof(void*))); // Vale até o fim do aplicativo.
        for (var i = 0; i < methods.Length; i++) table[i] = methods[i];
        return table;
    }

    private static Item* From(void* interop) => (Item*)((byte*)interop - sizeof(void*));

    private static int Find(Item* item, Guid* id, void** result)
    {
        if (result is null) return InvalidPointer;
        *result = *id == Unknown || *id == Inspectable || *id == Agile || *id == Effect || *id == EffectSource ? item : *id == Interop ? &item->Interop : null;
        if (*result is null) return NoInterface;
        Interlocked.Increment(ref item->References);
        return 0;
    }

    private static uint Release(Item* item)
    {
        var left = Interlocked.Decrement(ref item->References);
        if (left == 0)
        {
            Marshal.Release(item->Source);
            NativeMemory.Free(item);
        }

        return (uint)left;
    }

    [UnmanagedCallersOnly] private static int Query(Item* item, Guid* id, void** result) => Find(item, id, result);
    [UnmanagedCallersOnly] private static uint Add(Item* item) => (uint)Interlocked.Increment(ref item->References);
    [UnmanagedCallersOnly] private static uint Drop(Item* item) => Release(item);
    [UnmanagedCallersOnly] private static int InteropQuery(void* interop, Guid* id, void** result) => Find(From(interop), id, result);
    [UnmanagedCallersOnly] private static uint InteropAdd(void* interop) => (uint)Interlocked.Increment(ref From(interop)->References);
    [UnmanagedCallersOnly] private static uint InteropDrop(void* interop) => Release(From(interop));

    [UnmanagedCallersOnly]
    private static int GetIds(Item* item, uint* count, Guid** ids)
    {
        *count = 0;
        *ids = null;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int GetClass(Item* item, nint* name)
    {
        *name = 0; // Texto vazio.
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int GetTrust(Item* item, int* level)
    {
        *level = 0;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int GetName(Item* item, nint* name)
    {
        *name = 0; // Só um efeito animado precisa de nome.
        return 0;
    }

    [UnmanagedCallersOnly] private static int PutName(Item* item, nint name) => 0;

    [UnmanagedCallersOnly]
    private static int GetEffectId(void* interop, Guid* id)
    {
        *id = GaussianBlur;
        return 0;
    }

    [UnmanagedCallersOnly] private static int GetMapping(void* interop, char* name, uint* index, int* mapping) => InvalidArgument; // Nenhuma propriedade é animada.

    [UnmanagedCallersOnly]
    private static int GetPropertyCount(void* interop, uint* count)
    {
        *count = 3;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int GetProperty(void* interop, uint index, nint* value)
    {
        *value = 0;
        try
        {
            *value = index switch
            {
                0 => Box(From(interop)->Amount),
                1 => Box(1u), // Qualidade equilibrada, a padrão do Direct2D.
                2 => Box(0u), // Borda suave, idem.
                _ => throw new ArgumentOutOfRangeException(nameof(index)),
            };
            return 0;
        }
        catch (Exception e)
        {
            return e.HResult; // Uma exceção não pode atravessar para o Windows.
        }
    }

    [UnmanagedCallersOnly]
    private static int GetSource(void* interop, uint index, nint* source)
    {
        *source = 0;
        if (index != 0) return InvalidArgument;
        *source = From(interop)->Source;
        Marshal.AddRef(*source);
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int GetSourceCount(void* interop, uint* count)
    {
        *count = 1;
        return 0;
    }

    private static nint Box(float value) => Box(factory =>
    {
        nint boxed;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, float, nint*, int>)(*(void***)factory)[14])(factory, value, &boxed));
        return boxed;
    });

    private static nint Box(uint value) => Box(factory =>
    {
        nint boxed;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)factory)[11])(factory, value, &boxed));
        return boxed;
    });

    private static nint Box(Func<nint, nint> create)
    {
        var factory = Factory("Windows.Foundation.PropertyValue", Values);
        try
        {
            var boxed = create(factory);
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(boxed, in Value, out var value));
                return value;
            }
            finally
            {
                Marshal.Release(boxed);
            }
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    /// <summary>Fábrica de uma classe do Windows, a ser liberada por quem chamou.</summary>
    internal static nint Factory(string type, Guid id) => WithText(type, text =>
    {
        Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, id, out var factory));
        return factory;
    });

    internal static nint WithText(string value, Func<nint, nint> use)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(value, value.Length, out var text));
        try
        {
            return use(text);
        }
        finally
        {
            _ = WindowsDeleteString(text);
        }
    }

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint type, in Guid id, out nint factory);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string text, int length, out nint result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);
}
