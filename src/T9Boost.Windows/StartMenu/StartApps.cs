using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.StartMenu;

namespace T9Boost.Windows.StartMenu;

/// <param name="Pixels">Azul, verde, vermelho e opacidade de cada ponto, com a cor já multiplicada pela opacidade, de cima para baixo.</param>
public sealed record AppPicture(int Width, int Height, byte[] Pixels);

/// <summary>
/// Aplicativos que o Windows mostra no menu Iniciar, lidos da pasta "Aplicativos" do próprio Explorador (shell:AppsFolder), com os nomes e
/// os ícones que ele usa. Somente leitura. As chamadas do Explorador ficam em uma linha própria, fora da interface.
/// </summary>
public sealed partial class StartApps : IDisposable
{
    private const string Folder = @"shell:AppsFolder\";
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
    private readonly Thread _thread;

    public StartApps()
    {
        _thread = new Thread(() =>
        {
            foreach (var action in _work.GetConsumingEnumerable()) action();
        }) { IsBackground = true, Name = "T9Boost aplicativos", Priority = ThreadPriority.BelowNormal };
        _thread.SetApartmentState(ApartmentState.STA); // Exigido pelos objetos do Explorador.
        _thread.Start();
    }

    public Task<IReadOnlyList<StartApp>> ReadAsync() => Do(() => StartCatalog.Clean(Enumerate()), []);

    /// <summary>Nulo quando o Windows não tem imagem para o item.</summary>
    /// <param name="source">Identificador de um aplicativo ou o caminho completo de um arquivo.</param>
    public Task<AppPicture?> PictureAsync(string source, int size) => Do(() => Picture(Path.IsPathFullyQualified(source) ? source : Folder + source, size), null);

    /// <summary>
    /// A imagem de um aplicativo. O Windows entrega a de um programa qualquer quando o atalho aponta para uma versão que não existe mais ou
    /// quando guardou a imagem errada: nesses casos ela vem do próprio programa.
    /// </summary>
    public Task<AppPicture?> PictureAsync(StartApp app, int size) => Do(() =>
    {
        var picture = TryPicture(Folder + app.Id, size);
        if (picture is not null && !IsGeneric(picture, size)) return picture;
        foreach (var file in AppProgram.Files(app))
        {
            if (TryPicture(file, size) is { } own && !IsGeneric(own, size)) return own;
            if (Inside(file) is { } inside) return inside;
        }

        return picture;
    }, null);

    /// <summary>Traz a lista de fixados do menu original, pelo comando do próprio Windows. Vazia quando ele não responde.</summary>
    public async Task<IReadOnlyList<string>> ImportPinsAsync(IReadOnlyList<StartApp> apps, string directory)
    {
        var file = Path.Combine(directory, "menu-original.json");
        try
        {
            Directory.CreateDirectory(directory);
            File.Delete(file);
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", "Export-StartLayout -Path menu-original.json" }) info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process is null) return [];
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
                return [];
            }

            if (!File.Exists(file)) return [];
            var pins = StartCatalog.ParseLayout(await File.ReadAllTextAsync(file).ConfigureAwait(false));
            return await Do(() => StartCatalog.Match(apps, pins, link => Link(Environment.ExpandEnvironmentVariables(link))), []).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            LocalLog.Warn($"Fixados do menu original não lidos: {e.Message}");
            return [];
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Arquivo do próprio T9Boost: é refeito na próxima vez.
            }
        }
    }

    public void Dispose() => _work.CompleteAdding();

    private Task<T> Do<T>(Func<T> action, T fallback)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _work.Add(() =>
            {
                try
                {
                    completion.SetResult(action());
                }
                catch (Exception e) // Extensões de terceiros do Explorador podem falhar de qualquer forma.
                {
                    LocalLog.Warn($"Leitura dos aplicativos: {e.Message}");
                    completion.SetResult(fallback);
                }
            });
        }
        catch (InvalidOperationException)
        {
            completion.SetResult(fallback); // Encerrando.
        }

        return completion.Task;
    }

    private static List<StartApp> Enumerate()
    {
        var found = new List<StartApp>();
        SHCreateItemFromParsingName("shell:AppsFolder", 0, typeof(IShellItem2).GUID, out var item);
        var folder = (IShellItem2)item;
        try
        {
            var (handler, type) = (new Guid("94f60519-2850-4924-aa5a-d15e84868039") /* Itens da pasta. */, typeof(IEnumShellItems).GUID);
            folder.BindToHandler(0, in handler, in type, out var list);
            var items = (IEnumShellItems)list;
            while (items.Next(1, out var next, out var count) == 0 && count == 1)
            {
                try
                {
                    var name = Name(next, 0);
                    // O identificador pode ter barras ("{pasta}\Programa\x.exe"): só este formato o devolve inteiro.
                    if (Name(next, unchecked((int)0x80018001)) is { Length: > 0 } id && name is { Length: > 0 }) found.Add(new(id, name, Text(next, TargetPath)));
                }
                finally
                {
                    Marshal.FinalReleaseComObject(next);
                }
            }

            Marshal.FinalReleaseComObject(items);
        }
        finally
        {
            Marshal.FinalReleaseComObject(folder);
        }

        return found;
    }

    private static (string? Id, string? Target) Link(string link)
    {
        if (!File.Exists(link)) return (null, null);
        string? id = null;
        try
        {
            SHCreateItemFromParsingName(link, 0, typeof(IShellItem2).GUID, out var item);
            id = Text((IShellItem2)item, AppId);
            Marshal.FinalReleaseComObject(item);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            // Sem o identificador, valem o executável e o nome.
        }

        return (id, RecentFiles.Target(link));
    }

    private readonly Dictionary<int, AppPicture?> _generic = [];

    /// <summary>A mesma imagem que o Windows dá a um programa sem ícone próprio. Usado só na linha dos aplicativos.</summary>
    private bool IsGeneric(AppPicture picture, int size)
    {
        if (!_generic.TryGetValue(size, out var generic)) _generic[size] = generic = TryPicture(Path.Combine(Environment.SystemDirectory, "where.exe"), size); // Do Windows, sem ícone.
        return generic is not null && IconPixels.IsSame(picture.Pixels, generic.Pixels);
    }

    private static AppPicture? TryPicture(string path, int size)
    {
        try
        {
            return Picture(path, size);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            return null; // O item não existe mais.
        }
    }

    /// <summary>O maior ícone gravado no arquivo, sem passar pelas imagens que o Explorador guarda.</summary>
    private static AppPicture? Inside(string file)
    {
        const int largest = 256;
        if (PrivateExtractIcons(file, 0, largest, largest, out var icon, out _, 1, 0) is 0 or uint.MaxValue || icon == 0) return null;
        try
        {
            if (GetIconInfo(icon, out var parts) == 0) return null;
            try
            {
                return parts.Color != 0 && Read(parts.Color) is { } picture ? Finish(picture) : null;
            }
            finally
            {
                _ = DeleteObject(parts.Color);
                _ = DeleteObject(parts.Mask);
            }
        }
        finally
        {
            _ = DestroyIcon(icon);
        }
    }

    /// <summary>Um desenho pequeno no meio da imagem é recortado, e a cor é multiplicada pela opacidade.</summary>
    private static AppPicture Finish(AppPicture picture)
    {
        if (IconPixels.Small(picture.Pixels, picture.Width, picture.Height) is { } place) picture = new(place.Size, place.Size, IconPixels.Cut(picture.Pixels, picture.Width, place));
        IconPixels.Premultiply(picture.Pixels);
        return picture;
    }

    /// <summary>O maior tamanho em que o Windows estica um ícone pequeno em vez de pô-lo em uma moldura.</summary>
    private const int Unframed = 48;

    private static AppPicture? Picture(string path, int size)
    {
        SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var item);
        var factory = (IShellItemImageFactory)item;
        try
        {
            var picture = Image(factory, size);
            if (picture is not null && size > Unframed && IconPixels.Small(picture.Pixels, picture.Width, picture.Height) is not null) picture = Image(factory, Unframed) ?? picture;
            return picture is null ? null : Finish(picture);
        }
        finally
        {
            Marshal.FinalReleaseComObject(factory);
        }
    }

    private static AppPicture? Image(IShellItemImageFactory factory, int size)
    {
        const int iconOnly = 4;
        if (factory.GetImage(new NativeSize { Width = size, Height = size }, iconOnly, out var bitmap) < 0 || bitmap == 0) return null;
        try
        {
            return Read(bitmap);
        }
        finally
        {
            _ = DeleteObject(bitmap);
        }
    }

    private static unsafe AppPicture? Read(nint bitmap)
    {
        BitmapSection section;
        if (GetObject(bitmap, sizeof(BitmapSection), &section) == 0 || section.Width is <= 0 or > 1024 || section.Height is <= 0 or > 1024) return null;
        var header = new BitmapHeader { Size = 40, Width = section.Width, Height = -section.Height, Planes = 1, Bits = 32 };
        var pixels = new byte[section.Width * section.Height * 4];
        var context = CreateCompatibleDC(0);
        fixed (byte* p = pixels)
        {
            var lines = GetDIBits(context, bitmap, 0, (uint)section.Height, p, &header, 0);
            _ = DeleteDC(context);
            if (lines == 0) return null;
        }

        // Um ícone antigo, sem canal de opacidade, chega com ele todo zerado.
        var opaque = true;
        for (var i = 3; i < pixels.Length && opaque; i += 4) opaque = pixels[i] == 0;
        if (opaque) for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new(section.Width, section.Height, pixels);
    }

    private static string? Name(IShellItem2 item, int form)
    {
        if (item.GetDisplayName(form, out var text) < 0 || text == 0) return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static string? Text(IShellItem2 item, PropertyKey key)
    {
        if (item.GetString(in key, out var text) < 0 || text == 0) return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static readonly PropertyKey AppId = new() { Format = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 }, TargetPath = new() { Format = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 };

    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapSection
    {
        public int Type, Width, Height, Stride;
        public ushort Planes, Bits;
        public nint Pixels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, Bytes, X, Y, Used, Important;
    }

    // Posições dos métodos conforme shobjidl_core.h do SDK do Windows. Os que não são usados só guardam lugar.
    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(nint context, in Guid handler, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void GetParent(out nint parent);
        [PreserveSig] int GetDisplayName(int form, out nint name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(nint other, uint hint, out int order);
        void GetPropertyStore(int flags, in Guid type, out nint store);
        void GetPropertyStoreWithCreateObject(int flags, nint factory, in Guid type, out nint store);
        void GetPropertyStoreForKeys(nint keys, uint count, int flags, in Guid type, out nint store);
        void GetPropertyDescriptionList(in PropertyKey key, in Guid type, out nint list);
        void Update(nint context);
        void GetProperty(in PropertyKey key, nint value);
        void GetClassId(in PropertyKey key, out Guid value);
        void GetFileTime(in PropertyKey key, out long value);
        void GetInt32(in PropertyKey key, out int value);
        [PreserveSig] int GetString(in PropertyKey key, out nint value);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem2 item, out uint fetched);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out nint bitmap);
    }

#pragma warning disable SYSLIB1054 // Devolve um objeto COM, que o gerador de chamadas não atende.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object item);
#pragma warning restore SYSLIB1054

    private struct IconParts
    {
        public int IsIcon, X, Y;
        public nint Mask, Color;
    }

    [LibraryImport("user32.dll", EntryPoint = "PrivateExtractIconsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PrivateExtractIcons(string file, int index, int width, int height, out nint icon, out uint id, uint count, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetIconInfo(nint icon, out IconParts parts);

    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint icon);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static unsafe partial int GetObject(nint handle, int size, void* result);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int GetDIBits(nint context, nint bitmap, uint first, uint lines, byte* pixels, BitmapHeader* header, uint usage);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint handle);
}
