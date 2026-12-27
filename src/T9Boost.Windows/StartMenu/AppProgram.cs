using Microsoft.Win32;
using T9Boost.Core.Files;
using T9Boost.Core.StartMenu;

namespace T9Boost.Windows.StartMenu;

/// <summary>
/// O executável de um aplicativo da lista do Windows, também quando o atalho ficou para trás: alguns programas, como o Roblox, criam uma pasta
/// nova a cada versão e apagam a anterior. Somente leitura, só em discos do computador e só na pasta do próprio programa.
/// </summary>
public static class AppProgram
{
    private const int MostFolders = 200;

    /// <summary>O arquivo do atalho não existe mais.</summary>
    public static bool IsLost(StartApp app) => app.Target is { } target && IsProgram(target) && !File.Exists(target);

    /// <summary>Do mais certo para o menos: o do atalho, o mesmo arquivo em uma versão mais nova e o que o programa registrou no Windows.</summary>
    public static IEnumerable<string> Files(StartApp app)
    {
        if (app.Target is { } target && IsProgram(target))
        {
            if (File.Exists(target)) yield return target;
            else if (Newer(target) is { } newer) yield return newer;
        }

        if (Registered(app.Name) is { } registered) yield return registered;
        var name = StartCatalog.Normalize(app.Name);
        if (InstalledPrograms.Read().FirstOrDefault(p => p.Icon is not null && StartCatalog.Normalize(p.Name) is var other && (other == name || other.StartsWith(name + " ", StringComparison.Ordinal)))?.Icon is { } icon) yield return icon;
    }

    /// <summary>"Versions\version-antiga\Programa.exe" virou "Versions\version-nova\Programa.exe": o mais novo entre as pastas irmãs.</summary>
    internal static string? Newer(string target)
    {
        try
        {
            if (Path.GetDirectoryName(target) is not { } folder || Path.GetDirectoryName(folder) is not { } versions || Path.GetDirectoryName(versions) is null || !Directory.Exists(versions)) return null;
            // Em uma pasta comum, como Arquivos de Programas, as irmãs são outros programas.
            if (!IsVersion(Path.GetFileName(folder))) return null;
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
            return Directory.EnumerateDirectories(versions, "*", options).Take(MostFolders).Where(d => IsVersion(Path.GetFileName(d))).Select(d => new FileInfo(Path.Combine(d, Path.GetFileName(target))))
                .Where(f => f.Exists && PathGuard.IsInside(f.FullName, versions)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        static bool IsVersion(string name) => name.Any(char.IsAsciiDigit);
    }

    /// <summary>O Roblox se registra para abrir os links do site, sempre com a versão atual.</summary>
    private static string? Registered(string name)
    {
        if (StartCatalog.Normalize(name) is not ("roblox" or "roblox player")) return null;
        try
        {
            foreach (var scheme in new[] { "roblox-player", "roblox" })
            {
                using var key = Registry.ClassesRoot.OpenSubKey($@"{scheme}\shell\open\command");
                if (key?.GetValue(null) is not string command) continue;
                var file = command.StartsWith('"') ? command[1..].Split('"')[0] : command.Split(".exe", 2, StringSplitOptions.None)[0] + ".exe";
                if (IsProgram(file) && Path.GetFileName(file).StartsWith("Roblox", StringComparison.OrdinalIgnoreCase) && File.Exists(file)) return file;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Sem o registro, valem os outros lugares.
        }

        return null;
    }

    private static bool IsProgram(string file) => Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\", StringComparison.Ordinal) && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}
