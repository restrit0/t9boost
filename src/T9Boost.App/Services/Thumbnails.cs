using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace T9Boost.App.Services;

/// <summary>Miniaturas e ícones fornecidos pelo próprio Windows, carregados somente para as linhas visíveis.</summary>
public static partial class Thumbnails
{
    private const int Capacity = 400;
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<(string Path, Action<ImageSource> Ready)> Queue = new(new ConcurrentStack<(string, Action<ImageSource>)>());
    private static readonly Lazy<Thread> Worker = new(() =>
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "T9Boost miniaturas", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    });

    public static ImageSource? Request(string path, Action<ImageSource> ready)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        _ = Worker.Value;
        Queue.Add((path, ready));
        return null;
    }

    private static void Run()
    {
        foreach (var (path, ready) in Queue.GetConsumingEnumerable())
        {
            if (!Cache.TryGetValue(path, out var image))
            {
                image = Load(path);
                if (Cache.Count > Capacity) Cache.Clear();
                Cache[path] = image;
            }

            if (image is not null) Application.Current?.Dispatcher.BeginInvoke(() => ready(image));
        }
    }

    private static ImageSource? Load(string path)
    {
        // Gerar a miniatura lê o arquivo; a data de último acesso é devolvida ao valor anterior para não parecer utilização.
        DateTime? accessed = null;
        try
        {
            accessed = File.GetLastAccessTimeUtc(path);
            var id = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, 0, id, out var factory);
            factory.GetImage(new NativeSize { Width = 48, Height = 48 }, 0, out var bitmap);
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DeleteObject(bitmap);
                Marshal.FinalReleaseComObject(factory);
            }
        }
        catch (Exception) // Extensões de terceiros do Explorador podem falhar de qualquer forma; a linha apenas fica sem imagem.
        {
            return null;
        }
        finally
        {
            try
            {
                if (accessed is { } original && File.GetLastAccessTimeUtc(path) != original) File.SetLastAccessTimeUtc(path, original);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sem permissão para atributos.
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width, Height;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        void GetImage(NativeSize size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);
}
