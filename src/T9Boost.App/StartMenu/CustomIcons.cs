using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>
/// Ícones escolhidos pelo usuário para os menus do T9Boost. A imagem é copiada para a pasta do aplicativo: a original pode mudar de lugar ou
/// ser apagada. O programa, o atalho e o resto do Windows não mudam. Use da linha da interface.
/// </summary>
public sealed class CustomIcons(AppServices services, Func<string, Task<AppPicture?>> ofProgram)
{
    public const string Filter = "Imagens e programas|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.exe;*.lnk";
    private const int Size = 256;
    private const long Largest = 64 * 1024 * 1024;
    private readonly Dictionary<string, ImageSource?> _read = new(StringComparer.Ordinal);

    private string Folder => Path.Combine(services.Paths.DataDirectory, "icones-do-menu");
    private IReadOnlyDictionary<string, string> Chosen => services.Settings.Current.StartMenu.Icons;

    public bool Has(IEnumerable<string> keys) => keys.Any(k => FileOf(k) is not null);

    /// <summary>Nulo quando o usuário não escolheu um ícone ou quando a cópia não abre mais: vale o do programa.</summary>
    public ImageSource? Find(params IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (FileOf(key) is not { } file) continue;
            if (!_read.TryGetValue(file, out var image)) _read[file] = image = Open(Path.Combine(Folder, file), 0);
            if (image is not null) return image;
        }

        return null;
    }

    /// <summary>Falso quando o arquivo não é uma imagem que o Windows abre: nada muda.</summary>
    public async Task<bool> SetAsync(IReadOnlyList<string> keys, string source)
    {
        try
        {
            var picture = Path.GetExtension(source).ToUpperInvariant() is ".EXE" or ".LNK" ? StartLibrary.ToImage(await ofProgram(source)) : await Task.Run(() => new FileInfo(source).Length > Largest ? null : Open(source, Size));
            if (picture is null) return false;
            var name = $"{Guid.NewGuid():N}.png";
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Folder);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Square(picture)));
                using var file = File.Create(Path.Combine(Folder, name));
                encoder.Save(file);
            });
            Save(keys, name);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            LocalLog.Warn($"Ícone escolhido para o menu não foi copiado: {e.Message}");
            return false;
        }
    }

    public void Clear(IReadOnlyList<string> keys) => Save(keys, null);

    private void Save(IReadOnlyList<string> keys, string? file)
    {
        var before = Chosen;
        var after = before.Where(i => !keys.Contains(i.Key, StringComparer.OrdinalIgnoreCase)).ToDictionary(i => i.Key, i => i.Value, StringComparer.OrdinalIgnoreCase);
        if (file is not null) foreach (var key in keys) after[key] = file;
        services.Settings.Update(s => s with { StartMenu = s.StartMenu with { Icons = after } });
        foreach (var old in before.Values.Except(after.Values).Where(IsOwn))
        {
            _read.Remove(old);
            try
            {
                File.Delete(Path.Combine(Folder, old)); // Cópia feita pelo T9Boost, nunca o arquivo do usuário.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LocalLog.Warn($"Cópia de um ícone do menu não apagada: {e.Message}");
            }
        }
    }

    private string? FileOf(string key) => Chosen.FirstOrDefault(i => i.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value is { } file && IsOwn(file) ? file : null;

    /// <summary>Só o formato de nome que o T9Boost cria: as configurações nunca apontam para outra pasta.</summary>
    private static bool IsOwn(string file) => file.Length == 36 && file.EndsWith(".png", StringComparison.Ordinal) && Guid.TryParseExact(file[..32], "N", out _);

    /// <summary>A maior das imagens do arquivo: um .ico traz várias.</summary>
    private static BitmapSource? Open(string file, int limit)
    {
        try
        {
            using var stream = File.OpenRead(file);
            BitmapSource image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).ThenByDescending(f => f.Format.BitsPerPixel).First();
            if (limit > 0 && Math.Max(image.PixelWidth, image.PixelHeight) > limit)
            {
                stream.Position = 0;
                var small = new BitmapImage(); // Reduzida ao abrir: uma foto grande não ocupa a memória inteira.
                small.BeginInit();
                (small.CacheOption, small.StreamSource) = (BitmapCacheOption.OnLoad, stream);
                if (image.PixelWidth >= image.PixelHeight) small.DecodePixelWidth = limit;
                else small.DecodePixelHeight = limit;
                small.EndInit();
                image = small;
            }

            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Uma imagem comprida fica inteira, no meio de um quadrado transparente.</summary>
    private static BitmapSource Square(BitmapSource image)
    {
        var side = Math.Min(Size, Math.Max(image.PixelWidth, image.PixelHeight));
        var scale = (double)side / Math.Max(image.PixelWidth, image.PixelHeight);
        var (width, height) = (image.PixelWidth * scale, image.PixelHeight * scale);
        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using (var dc = drawing.RenderOpen()) dc.DrawImage(image, new Rect((side - width) / 2, (side - height) / 2, width, height));
        var target = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        target.Render(drawing);
        target.Freeze();
        return target;
    }
}
