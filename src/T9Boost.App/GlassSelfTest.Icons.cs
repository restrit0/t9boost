using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using T9Boost.App.Services;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows.Icons;

namespace T9Boost.App;

/// <summary>A pasta amarela comum, vista na janela do Explorador: vira a do T9Boost, continua depois de reiniciar o Explorador e volta.</summary>
internal sealed partial class GlassSelfTest
{
    private async Task FolderIconsAsync()
    {
        var folder = Directory.CreateDirectory(Path.Combine(output, "Pastas comuns")).FullName;
        foreach (var i in Enumerable.Range(1, 6)) Directory.CreateDirectory(Path.Combine(folder, $"Pasta {i}"));
        await File.WriteAllTextAsync(Path.Combine(folder, "Pasta 1", "a.txt"), "x").ConfigureAwait(false);
        var icons = AppServices.CreateIcons(_paths, new ChangeStore(new Database(_paths.DatabaseFile)));
        // O Windows Server mostra só ícones, sem prévias. O Windows de casa mostra as prévias.
        using (var options = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced")) options.SetValue("IconsOnly", 0);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var (id, number) in new[] { ("{4BD8D571-6D19-48D3-BE97-422220080E43}", 108), ("{FDD39AD0-238F-46AF-ADB4-6C85480369C7}", 112), ("{33E28130-4E1E-4676-835A-98395C3BC3BB}", 113), ("{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", 183), ("{374DE290-123F-4565-9164-39C4925E467B}", 184), ("{18989B1D-99B5-455B-841C-AB7C74E4DDFC}", 189),
            ("{7D1D3A04-DEBB-4115-95CF-2F29DA2920DA}", 18), ("{1777F761-68AD-4D8A-87BD-30B759FA33DD}", 115), ("{56784854-C6CB-462B-8169-88E350ACB882}", 181), ("{BFB9D5E0-C6A9-404C-B2B2-AE6DB6AF4968}", 185), ("{4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4}", 186) })
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FolderDescriptions\" + id);
            Check((key?.GetValue("Icon") as string)?.EndsWith($"imageres.dll,-{number}", StringComparison.OrdinalIgnoreCase) == true, $"o Windows usa o ícone {number} em {key?.GetValue("Name")} ({key?.GetValue("Icon")})");
        }

        _measures["explorador_icones"] = $"{string.Join(", ", WindowsIconSystem.ExplorerGroups().Select(g => g.Number))}; trocados {string.Join(", ", new WindowsIconSystem().ExplorerIcons())}";
        _measures["explorador_atalho"] = ShortcutIcon();
        var barBefore = await BarColorsAsync("original").ConfigureAwait(false);
        Check(barBefore.Yellow > 40, $"o Explorador está na barra, com a pasta amarela do Windows ({barBefore})");
        var before = await FolderColorsAsync(folder, "pastas-originais", c => c.Yellow > 15000).ConfigureAwait(false);
        var ownBefore = await FolderColorsAsync(profile, "pastas-pessoais-originais", c => c.Yellow > 15000).ConfigureAwait(false);

        icons.Apply();
        var reading = await _manager.ApplyAsync(_settings with { FolderIcons = true }, null, default).ConfigureAwait(false);
        ExpectActive(reading, "ícones das pastas");
        Check(reading.Folders == GlassPartStatus.Applied && File.Exists(_manager.FolderLibrary), $"ícones das pastas: entregues ao Explorador ({reading.Folders})");
        var clock = Stopwatch.StartNew();
        var back = await ExplorerReload.RunAsync().ConfigureAwait(false);
        _measures["explorador_recarregado_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
        Check(back && clock.Elapsed < TimeSpan.FromSeconds(10), $"a barra volta logo depois de recarregar ({clock.Elapsed.TotalSeconds:0.0} s)");
        await Task.Delay(3000).ConfigureAwait(false);
        Check(VisibleFolder() != 0, "a pasta que estava aberta é reaberta");
        bool Changed((int Yellow, int Blue) now, (int Yellow, int Blue) was, int more) => now.Yellow < was.Yellow / 4 && now.Blue > was.Blue + more;
        var changed = await FolderColorsAsync(folder, "pastas-trocadas", c => Changed(c, before, before.Yellow / 3)).ConfigureAwait(false);
        Check(Changed(changed, before, before.Yellow / 3), $"a pasta comum é a do T9Boost ({before} para {changed})");
        var barChanged = await BarColorsAsync("trocado").ConfigureAwait(false);
        Check(barChanged.Yellow < barBefore.Yellow / 4 && barChanged.Blue > barBefore.Yellow / 3, $"o Explorador da barra é o do T9Boost ({barBefore} para {barChanged})");
        var ownChanged = await FolderColorsAsync(profile, "pastas-pessoais-trocadas", c => Changed(c, ownBefore, 8000)).ConfigureAwait(false);
        Check(Changed(ownChanged, ownBefore, 8000), $"as pastas pessoais são as do T9Boost ({ownBefore} para {ownChanged})");
        ExpectActive(_manager.Read(_settings), "o Windows Glass continua depois de recarregar o Explorador");

        icons.Restore();
        reading = await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false);
        Check(reading.Folders == GlassPartStatus.Off, "ícones das pastas: módulo retirado");
        Check(await ExplorerReload.RunAsync().ConfigureAwait(false), "a barra volta depois de devolver os originais");
        await Task.Delay(3000).ConfigureAwait(false);
        bool Original((int Yellow, int Blue) now) => now.Yellow > before.Yellow * 3 / 4 && now.Blue < before.Blue + (before.Yellow / 6);
        var original = await FolderColorsAsync(folder, "pastas-devolvidas", Original).ConfigureAwait(false);
        Check(Original(original), $"a pasta comum volta a ser a do Windows ({before} e {original})");
        var barBack = await BarColorsAsync("devolvido").ConfigureAwait(false);
        Check(barBack.Yellow > barBefore.Yellow * 3 / 4 && barBack.Blue <= barBefore.Blue + 20, $"o Explorador da barra volta a ser o do Windows ({barBefore} e {barBack})");
        CloseFolders();
        await Task.Delay(5000).ConfigureAwait(false);
        var bar = FindWindow("Shell_TrayWnd", null);
        Check(bar != 0 && Buttons().Contains("StartButton"), $"a barra continua inteira depois das duas trocas ({bar}: {(bar == 0 ? "" : string.Join(", ", Buttons()))})");
        ExpectActive(_manager.Read(_settings), "o Windows Glass continua depois das duas trocas");
    }

    /// <summary>De onde o atalho do Explorador, que a barra usa, tira o ícone.</summary>
    private static string ShortcutIcon()
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "File Explorer.lnk");
            return File.Exists(file) ? $"{shell.CreateShortcut(file).IconLocation}" : "sem atalho";
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    /// <summary>As cores do botão do Explorador na barra. O desenho chega alguns segundos depois de a barra voltar.</summary>
    private async Task<(int Yellow, int Blue)> BarColorsAsync(string name)
    {
        await Task.Delay(1500).ConfigureAwait(false);
        var button = Elements().FirstOrDefault(e => e.Current.AutomationId.Contains("Windows.Explorer", StringComparison.OrdinalIgnoreCase));
        if (button is null)
        {
            _measures["barra_explorador_" + name] = "ausente: " + string.Join(", ", Buttons());
            return default;
        }

        var area = button.Current.BoundingRectangle;
        var picture = Capture((int)area.Left, (int)area.Top, (int)area.Width, (int)area.Height);
        Save(picture, "barra-explorador-" + name, 6);
        var counts = Count(picture.Pixels);
        _measures["barra_explorador_" + name] = $"{button.Current.AutomationId}: {counts}";
        return counts;
    }

    /// <summary>Com ícones grandes, quantos pontos da área das pastas, na foto da tela, têm o amarelo do Windows e o azul do T9Boost.</summary>
    /// <param name="ready">Logo depois de recarregar, o Explorador ainda está desenhando: fotografa de novo até isto valer, no máximo quatro vezes.</param>
    private async Task<(int Yellow, int Blue)> FolderColorsAsync(string folder, string photo, Func<(int Yellow, int Blue), bool> ready)
    {
        CloseFolders();
        await Task.Delay(800).ConfigureAwait(false);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        shell.MinimizeAll();
        await Task.Delay(800).ConfigureAwait(false);
        shell.Open(folder);
        for (var i = 0; ; i++)
        {
            await Task.Delay(3500).ConfigureAwait(false);
            foreach (var window in shell.Windows())
            {
                if ((string?)window.LocationURL is not { Length: > 0 } address || !string.Equals(new Uri(address).LocalPath, folder, StringComparison.OrdinalIgnoreCase)) continue;
                window.Document.CurrentViewMode = 1;
                window.Document.IconSize = 96;
            }

            await Task.Delay(2500).ConfigureAwait(false);
            await PhotoAsync("barra-" + photo).ConfigureAwait(false);
            var counts = Colors(Directory.GetFiles(output, $"*-barra-{photo}-explorador.jpg").Single());
            if (ready(counts) || i == 3) return counts;
        }
    }

    private static (int Yellow, int Blue) Colors(string photo)
    {
        using var file = File.OpenRead(photo);
        // Só onde ficam as pastas: a coluna da esquerda, a barra de vidro e o papel de parede também têm azul.
        var area = new CroppedBitmap(BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], new(290, 215, 710, 425));
        var image = new FormatConvertedBitmap(area, PixelFormats.Bgr32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return Count(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels));
    }

    private static (int Yellow, int Blue) Count(ReadOnlySpan<uint> pixels)
    {
        var (yellow, blue) = (0, 0);
        foreach (var pixel in pixels)
        {
            var (r, g, b) = ((pixel >> 16) & 255, (pixel >> 8) & 255, pixel & 255);
            if (r > 235 && g is > 175 and < 236 && b < 170) yellow++;
            else if (b > 215 && g is > 125 and < 215 && r < 150) blue++;
        }

        return (yellow, blue);
    }

    private static void CloseFolders()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var open = new List<dynamic>();
        foreach (var window in shell.Windows()) open.Add(window);
        foreach (var window in open) window?.Quit();
    }
}
