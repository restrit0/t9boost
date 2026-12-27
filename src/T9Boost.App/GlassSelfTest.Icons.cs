using System.Diagnostics;
using System.IO;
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

        var before = await FolderColorsAsync(folder).ConfigureAwait(false);
        var ownBefore = await FolderColorsAsync(profile).ConfigureAwait(false);
        await PhotoAsync("barra-pastas-pessoais-original").ConfigureAwait(false);

        // SONDA: de que recurso sai a pasta que o Windows desenha por baixo da prévia.
        icons.Apply();
        static byte[] Art(string name) { using var source = AppServices.OpenIcon(name); using var copy = new MemoryStream(); source.CopyTo(copy); return copy.ToArray(); }
        var folders = Core.Icons.IconCatalog.FolderResources.ToDictionary(f => f.Number, f => Art(f.Icon));
        var everything = Enumerable.Range(1, 420).ToDictionary(n => n, n => folders.GetValueOrDefault(n) ?? Art(n switch { 5 => "lixeira", 6 => "video", 1 or 2 => "audio", < 60 => "rede", < 120 => "texto", _ => "disco" }));
        var original1 = await File.ReadAllBytesAsync(_manager.FolderLibrary).ConfigureAwait(false);
        foreach (var (probe, all) in new[] { ("1-icones", "0"), ("2-tudo", "1") })
        {
            GlassPlan.All = all;
            await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false);
            await File.WriteAllBytesAsync(_manager.FolderLibrary, Core.Icons.IconLibrary.Build(everything)).ConfigureAwait(false);
            await _manager.ApplyAsync(_settings with { FolderIcons = true }, null, default).ConfigureAwait(false);
            await ExplorerReload.RunAsync(folderPreviews: true).ConfigureAwait(false);
            await Task.Delay(3000).ConfigureAwait(false);
            _measures["sonda_" + probe] = (await FolderColorsAsync(folder).ConfigureAwait(false)).ToString();
            await PhotoAsync("barra-sonda-" + probe).ConfigureAwait(false);
        }

        GlassPlan.All = "0";
        await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false);
        await File.WriteAllBytesAsync(_manager.FolderLibrary, original1).ConfigureAwait(false);

        icons.Apply();
        var reading = await _manager.ApplyAsync(_settings with { FolderIcons = true }, null, default).ConfigureAwait(false);
        ExpectActive(reading, "ícones das pastas");
        Check(reading.Folders == GlassPartStatus.Applied && File.Exists(_manager.FolderLibrary), $"ícones das pastas: entregues ao Explorador ({reading.Folders})");
        var clock = Stopwatch.StartNew();
        var back = await ExplorerReload.RunAsync(folderPreviews: true).ConfigureAwait(false);
        _measures["explorador_recarregado_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1);
        Check(back && clock.Elapsed < TimeSpan.FromSeconds(10), $"a barra volta logo depois de recarregar ({clock.Elapsed.TotalSeconds:0.0} s)");
        await Task.Delay(3000).ConfigureAwait(false);
        Check(VisibleFolder() != 0, "a pasta que estava aberta é reaberta");
        var changed = await FolderColorsAsync(folder).ConfigureAwait(false);
        Check(changed.Yellow < before.Yellow / 4 && changed.Blue > before.Blue + (before.Yellow / 3), $"a pasta comum é a do T9Boost ({before} para {changed})");
        await PhotoAsync("barra-icones-trocados").ConfigureAwait(false);
        var ownChanged = await FolderColorsAsync(profile).ConfigureAwait(false);
        await PhotoAsync("barra-pastas-pessoais-trocadas").ConfigureAwait(false);
        Check(ownChanged.Yellow < ownBefore.Yellow / 4 && ownChanged.Blue > ownBefore.Blue + 8000, $"as pastas pessoais são as do T9Boost ({ownBefore} para {ownChanged})");
        ExpectActive(_manager.Read(_settings), "o Windows Glass continua depois de recarregar o Explorador");

        icons.Restore();
        reading = await _manager.ApplyAsync(_settings, null, default).ConfigureAwait(false);
        Check(reading.Folders == GlassPartStatus.Off, "ícones das pastas: módulo retirado");
        Check(await ExplorerReload.RunAsync(folderPreviews: false).ConfigureAwait(false), "a barra volta depois de devolver os originais");
        await Task.Delay(3000).ConfigureAwait(false);
        var original = await FolderColorsAsync(folder).ConfigureAwait(false);
        Check(original.Yellow > before.Yellow * 3 / 4 && original.Blue < before.Blue + (before.Yellow / 6), $"a pasta comum volta a ser a do Windows ({before} e {original})");
        CloseFolders();
        await Task.Delay(5000).ConfigureAwait(false);
        var bar = FindWindow("Shell_TrayWnd", null);
        Check(bar != 0 && Buttons().Contains("StartButton"), $"a barra continua inteira depois das duas trocas ({bar}: {(bar == 0 ? "" : string.Join(", ", Buttons()))})");
        ExpectActive(_manager.Read(_settings), "o Windows Glass continua depois das duas trocas");
        await _manager.RemoveAsync().ConfigureAwait(false);
    }

    /// <summary>Com ícones grandes, quantos pontos da janela têm o amarelo do Windows e o azul do T9Boost.</summary>
    private static async Task<(int Yellow, int Blue)> FolderColorsAsync(string folder)
    {
        CloseFolders();
        await Task.Delay(800).ConfigureAwait(false);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        shell.MinimizeAll();
        await Task.Delay(800).ConfigureAwait(false);
        shell.Open(folder);
        await Task.Delay(3500).ConfigureAwait(false);
        foreach (var window in shell.Windows())
        {
            if ((string?)window.LocationURL is not { Length: > 0 } address || !string.Equals(new Uri(address).LocalPath, folder, StringComparison.OrdinalIgnoreCase)) continue;
            window.Document.CurrentViewMode = 1;
            window.Document.IconSize = 96;
        }

        SetWindowPos(VisibleFolder(), -1, 120, 60, 880, 600, 0x10); // Sempre do mesmo tamanho e à frente: ao recarregar, o Windows reabre a janela menor, atrás das outras.

        // Espera os ícones aparecerem: logo depois de recarregar, o Explorador ainda está desenhando cada um.
        (int Yellow, int Blue) last = (0, 0);
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(1500).ConfigureAwait(false);
            if (VisibleFolder() is not (not 0 and var visible) || !WindowInterop.GetWindowRect(visible, out var area)) continue;
            var counts = ScreenPixels.Count(area.Left, area.Top, area.Right, area.Bottom, (r, g, b) => r > 235 && g is > 175 and < 236 && b < 170, (r, g, b) => b > 215 && g is > 125 and < 215 && r < 150);
            if (last == (counts[0], counts[1]) && counts[0] + counts[1] > 5000) break;
            last = (counts[0], counts[1]);
        }

        return last;
    }

    private static void CloseFolders()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var open = new List<dynamic>();
        foreach (var window in shell.Windows()) open.Add(window);
        foreach (var window in open) window?.Quit();
    }
}
