using Microsoft.Win32;
using T9Boost.Core.Files;
using T9Boost.Core.Games;

namespace T9Boost.Windows.StartMenu;

/// <summary>Imagens de um jogo que já estão no computador: a capa que a Steam guardou e o executável, de onde sai o ícone. Nada é baixado.</summary>
public static class GameArt
{
    private static readonly string[] NotTheGame = ["crash", "unins", "setup", "redist", "launcher", "helper", "report", "easyanticheat", "battleye", "vc_", "dxsetup", "touchup", "cleanup", "server"];

    public static string? Cover(InstalledGame game)
    {
        if (game.Launcher != "Steam" || !game.Id.All(char.IsAsciiDigit)) return null;
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return null;
            var cache = Path.Combine(Path.GetFullPath(steam), "appcache", "librarycache");
            var old = Path.Combine(cache, game.Id + "_library_600x900.jpg");
            if (File.Exists(old)) return old;
            var folder = Path.Combine(cache, game.Id);
            if (!Directory.Exists(folder)) return null;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(folder, "library_600x900*.jpg", options).Concat(Directory.EnumerateFiles(folder, "library_capsule*.jpg", options)).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// De onde sai o ícone oficial: o arquivo que a Steam usa no atalho do jogo, anotado por ela na lista de programas instalados; depois, o
    /// executável conhecido do jogo e, por fim, o maior da pasta.
    /// </summary>
    public static string? IconSource(InstalledGame game)
    {
        if (game.Launcher == "Steam" && game.Id.All(char.IsAsciiDigit) && StoreIcon(game.Id) is { } icon) return icon;
        return Executable(game);
    }

    private static string? StoreIcon(string id)
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = machine.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {id}");
                if ((key?.GetValue("DisplayIcon") as string)?.Trim('"') is { Length: > 0 } file && Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\", StringComparison.Ordinal) && Path.GetExtension(file).ToUpperInvariant() is ".ICO" or ".EXE" && File.Exists(file)) return file;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Sem a anotação da Steam, vale o executável.
        }

        return null;
    }

    /// <summary>O executável conhecido do jogo ou o maior, fora os de instalação e de proteção: é o que desenha o jogo em quase todos.</summary>
    public static string? Executable(InstalledGame game)
    {
        try
        {
            if (!Directory.Exists(game.Directory)) return null;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
            return new DirectoryInfo(game.Directory).EnumerateFiles("*.exe", options)
                .Where(f => PathGuard.IsInside(f.FullName, game.Directory) && !NotTheGame.Any(n => f.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).OrderByDescending(f => KnownGames.Find(f.Name) is not null).ThenByDescending(f => f.Length).FirstOrDefault()?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
