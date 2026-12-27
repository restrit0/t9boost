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
        var before = await FolderColorsAsync(folder).ConfigureAwait(false);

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
        Check(FindWindow("Shell_TrayWnd", null) != 0 && Buttons().Contains("StartButton"), "a barra continua inteira depois das duas trocas");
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
            if (((string?)window.LocationURL)?.Contains("Pastas%20comuns", StringComparison.Ordinal) != true) continue;
            window.Document.CurrentViewMode = 1;
            window.Document.IconSize = 96;
        }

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
