using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Icons;
using T9Boost.Core.Recovery;

namespace T9Boost.App;

/// <summary>Os ícones pelos mesmos comandos dos botões, conferidos pela imagem que o Windows entrega a qualquer programa.</summary>
internal sealed partial class SelfTest
{
    private async Task IconsAsync()
    {
        double Settled() { T9Boost.Windows.OwnMemory.Release(); return PrivateMegabytes(); }
        app.Model.Navigate("Glass");
        var page = (PersonalizationViewModel)app.Model.Page;
        await IdleAsync(page);
        var memory = $"antes {Settled()}";
        page.SetTabCommand.Execute("Icons");
        var icons = page.Icons;
        for (var i = 0; i < 50 && icons.Icons.Count == 0; i++) await Task.Delay(100);
        Expect(icons.Icons.Count == IconCatalog.Icons.Count && !icons.IsOn, "A página de ícones não começou nos originais ou está sem amostras.");
        await Task.Delay(300);
        Capture("icones-1-originais");
        memory += $", na aba {Settled()}";

        var folder = Directory.CreateDirectory(Path.Combine(output, "vista")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "pasta"));
        foreach (var file in new[] { "nota.txt", "ajuste.ini", "pacote.zip", "comando.bat" }) await File.WriteAllTextAsync(Path.Combine(folder, file), "x");
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        var places = new (string Name, string Path, string Icon)[]
        {
            ("Este Computador", "shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "computador"), ("Lixeira", "shell:::" + IconCatalog.Trash, ""), ("disco do Windows", drive, "disco-sistema"),
            ("texto", Path.Combine(folder, "nota.txt"), "texto"), ("configuração", Path.Combine(folder, "ajuste.ini"), "configuracao"), ("compactado", Path.Combine(folder, "pacote.zip"), "compactado"),
        };
        var before = await ShownAsync();
        var trash = Trash();

        await icons.ToggleCommand.ExecuteAsync(null);
        Expect(icons is { IsOn: true, Condition: IconCondition.Applied }, "Os ícones não foram trocados: " + icons.Condition);
        await Task.Delay(1500);
        Capture("icones-2-trocados");
        var now = await ShownAsync();
        foreach (var (name, _, icon) in places)
        {
            Expect(!Same(before[name], now[name]), $"O Windows ainda mostra o ícone antigo: {name}.");
            if (icon.Length > 0) Expect(Distance(now[name], Drawn(icon)) < 12, $"O Windows não mostra o desenho do T9Boost: {name} ({Distance(now[name], Drawn(icon)):0.0}).");
        }

        Expect(services.Changes.Active().Count(c => c.Kind == ChangeKind.Icons) == 1, "A troca de ícones não está no T9Recovery.");
        Expect(AppServices.CreateIcons(services.Paths, services.Changes).Read() == IconCondition.Applied, "Reaberto, o T9Boost não reconhece os ícones trocados.");
        await icons.ToggleCommand.ExecuteAsync(null);
        Expect(icons is { IsOn: false }, "Os ícones originais não voltaram.");
        await Task.Delay(1500);
        var after = await ShownAsync();
        foreach (var (name, _, _) in places.Where(p => p.Name != "Lixeira")) Expect(Same(before[name], after[name]), $"O ícone original não voltou: {name}.");
        // O Windows troca o valor em uso entre vazia e cheia quando o Explorador recarrega: vale o par original, e o desenho não pode ser o nosso.
        var (returned, seen) = (Trash(), after["Lixeira"]);
        var ours = new[] { IconCatalog.TrashEmpty, IconCatalog.TrashFull }.Min(i => Distance(seen, Drawn(i)));
        Expect(returned.Empty == trash.Empty && returned.Full == trash.Full && (returned.Now == trash.Now || returned.Now == trash.Empty || returned.Now == trash.Full) && !Same(now["Lixeira"], seen) && (ours > 12 || Same(before["Lixeira"], seen)),
            $"O ícone original não voltou: Lixeira (de {trash} para {returned}, distância {ours:0.0}).");
        page.SetTabCommand.Execute("Glass");
        await IdleAsync(page);
        Expect(icons.Icons.Count == 0, "As amostras dos ícones continuam na memória fora da aba.");
        _measures["memoria_icones_mb"] = memory + $", depois {Settled()}";

        static (string? Now, string? Empty, string? Full) Trash()
        {
            var system = new Windows.Icons.WindowsIconSystem();
            string? Text(string name) => system.Read(new(IconCatalog.Objects + IconCatalog.Trash + @"\DefaultIcon", name))?.Text;
            return (Text(""), Text("empty"), Text("full"));
        }

        // Em um processo novo, como um programa aberto depois da troca: cada processo guarda os ícones que já viu.
        async Task<Dictionary<string, byte[]>> ShownAsync()
        {
            var file = Path.Combine(output, "icones-vistos.json");
            await File.WriteAllTextAsync(file, System.Text.Json.JsonSerializer.Serialize(places.ToDictionary(p => p.Name, p => p.Path)));
            using (var reader = System.Diagnostics.Process.Start(Environment.ProcessPath!, ["--autoteste-icones", file])) await reader.WaitForExitAsync();
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, byte[]>>(await File.ReadAllTextAsync(file))!;
        }
    }

    /// <summary>Troca cada caminho do arquivo pela imagem que o Windows entrega para ele.</summary>
    internal static int WriteShownIcons(string file)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true") return 87;
        var paths = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(paths.ToDictionary(p => p.Key, p => Shown(p.Value))));
        return 0;
    }

    /// <summary>O ícone de 48 pixels que o Explorador usa, pela mesma função dele.</summary>
    private static byte[] Shown(string path)
    {
        var type = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref type, out var item) != 0 || item is null) return [];
        try
        {
            if (item.GetImage(new() { Width = 48, Height = 48 }, 4, out var bitmap) != 0) return [];
            try
            {
                return Pixels(Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static byte[] Drawn(string icon) => Pixels(IconsViewModel.Picture(icon, 48));

    /// <summary>Só o miolo, que é opaco: as duas origens tratam a borda transparente de formas diferentes.</summary>
    private static byte[] Pixels(BitmapSource source)
    {
        var plain = new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        if (plain.PixelWidth != 48 || plain.PixelHeight != 48) return [];
        var pixels = new byte[48 * 48 * 4];
        plain.CopyPixels(pixels, 48 * 4, 0);
        return [.. from y in Enumerable.Range(16, 16) from x in Enumerable.Range(16, 16) from c in Enumerable.Range(0, 3) select pixels[(((y * 48) + x) * 4) + c]];
    }

    private static bool Same(byte[] a, byte[] b) => a.Length > 0 && a.AsSpan().SequenceEqual(b);
    private static double Distance(byte[] a, byte[] b) => a.Length == 0 || a.Length != b.Length ? 255 : a.Zip(b, (x, y) => (double)Math.Abs(x - y)).Average();

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageSize
    {
        public int Width, Height;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(ImageSize size, int flags, out nint bitmap);
    }

#pragma warning disable SYSLIB1054 // A interface COM só é usada aqui, no autoteste.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid type, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);
#pragma warning restore SYSLIB1054
}
