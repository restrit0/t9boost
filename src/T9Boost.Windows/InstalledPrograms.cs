using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;

namespace T9Boost.Windows;

public sealed record UninstallResult(string Name, bool Removed, string? Message);

/// <summary>Programas registrados no Windows, as aberturas que ele registra e a desinstalação pelo mecanismo oficial de cada um.</summary>
public static class InstalledPrograms
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string LaunchKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";

    private static readonly long EarliestLaunch = new DateTime(2006, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();

    private static readonly (string Id, RegistryHive Hive, RegistryView View)[] Sources =
    [
        ("Computador64", RegistryHive.LocalMachine, RegistryView.Registry64), ("Computador32", RegistryHive.LocalMachine, RegistryView.Registry32), ("Usuario", RegistryHive.CurrentUser, RegistryView.Registry64),
    ];

    public static IReadOnlyList<InstalledProgram> Read()
    {
        var programs = new List<InstalledProgram>();
        foreach (var (id, hive, view) in Sources)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(UninstallKey);
            foreach (var name in list?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var key = list!.OpenSubKey(name);
                    if (key is not null && Parse($"{id}|{name}", key) is { } program) programs.Add(program);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    LocalLog.Warn($"Programa ilegível: {name}");
                }
            }
        }

        // O mesmo programa pode se registrar nas duas visões.
        return [.. programs.GroupBy(p => (p.Name.ToLowerInvariant(), p.Version)).Select(g => g.OrderByDescending(p => p.Uninstaller.Length > 0).ThenByDescending(p => p.Size ?? 0).First())];
    }

    public static InstalledProgram? Find(string id)
    {
        if (id.Split('|', 2) is not [var source, var name] || name.Contains('\\') || Sources.FirstOrDefault(s => s.Id == source) is not { Id: not null } found) return null;
        using var root = RegistryKey.OpenBaseKey(found.Hive, found.View);
        using var key = root.OpenSubKey($@"{UninstallKey}\{name}");
        return key is null ? null : Parse(id, key);
    }

    private static InstalledProgram? Parse(string id, RegistryKey key)
    {
        string Text(string value) => (key.GetValue(value) as string)?.Trim() ?? "";
        int Number(string value) => key.GetValue(value) is int number ? number : 0;

        var name = Text("DisplayName");
        // Mesmos critérios das Configurações do Windows: componentes e atualizações não são programas.
        if (name.Length == 0 || Number("SystemComponent") == 1 || Text("ParentKeyName").Length > 0 || Text("ReleaseType") is "Security Update" or "Update Rollup" or "Hotfix") return null;
        DateTime? installed = DateTime.TryParseExact(Text("InstallDate"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
        var icon = Text("DisplayIcon");
        if (icon.LastIndexOf(',') is var comma and > 0 && int.TryParse(icon[(comma + 1)..], out _)) icon = icon[..comma];
        icon = Environment.ExpandEnvironmentVariables(icon.Trim('"', ' '));
        return new()
        {
            Id = id, Name = name, Publisher = Text("Publisher"), Version = Text("DisplayVersion"), InstalledUtc = installed,
            Size = Number("EstimatedSize") is > 0 and var kilobytes ? kilobytes * 1024L : null, Location = OwnFolder(Text("InstallLocation").Trim('"')),
            Icon = Path.IsPathFullyQualified(icon) && File.Exists(icon) ? icon : null, Uninstaller = Number("NoRemove") == 1 ? "" : Text("UninstallString"),
        };
    }

    /// <summary>Alguns instaladores registram uma pasta comum, como "Arquivos de Programas"; ela não identifica o programa.</summary>
    private static string? OwnFolder(string path)
    {
        if (!PathGuard.TryNormalize(path, out var folder) || Path.GetPathRoot(folder) == folder || !Directory.Exists(folder)) return null;
        Environment.SpecialFolder[] shared =
        [
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData,
        ];
        return shared.Any(s => PathGuard.IsInside(Environment.GetFolderPath(s), folder)) ? null : folder;
    }

    /// <summary>
    /// Aberturas feitas pelo menu Iniciar, pela barra de tarefas ou pelo Explorador, que o Windows guarda para ordenar o menu. Somente leitura;
    /// nada sai do computador.
    /// </summary>
    public static Task<IReadOnlyList<LaunchRecord>> LaunchesAsync()
    {
        var completion = new TaskCompletionSource<IReadOnlyList<LaunchRecord>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(Launches());
            }
            catch (Exception e)
            {
                LocalLog.Error("Registro de aberturas indisponível.", e);
                completion.SetResult([]);
            }
        }) { IsBackground = true, Name = "T9Boost aberturas" };
        thread.SetApartmentState(ApartmentState.STA); // Exigido para resolver atalhos.
        thread.Start();
        return completion.Task;
    }

    private static List<LaunchRecord> Launches()
    {
        var result = new List<LaunchRecord>();
        using var root = Registry.CurrentUser.OpenSubKey(LaunchKey);
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var count = root!.OpenSubKey(id + @"\Count");
            foreach (var encoded in count?.GetValueNames() ?? [])
            {
                var name = Decode(encoded);
                // Entradas "UEME_" são controles internos do Windows, não aberturas, e o campo da data pode conter outra coisa.
                if (name.StartsWith("UEME_", StringComparison.Ordinal) || count!.GetValue(encoded) is not byte[] { Length: >= 68 } data) continue;
                var stamp = BitConverter.ToInt64(data, 60);
                if (stamp < EarliestLaunch || stamp > DateTime.UtcNow.AddDays(1).ToFileTimeUtc()) continue;
                var target = Resolve(name);
                result.Add(new(target, DateTime.FromFileTimeUtc(stamp)));
                if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(target) && RecentFiles.Target(target) is { Length: > 0 } program)
                    result.Add(new(program, DateTime.FromFileTimeUtc(stamp)));
            }
        }

        return result;
    }

    /// <summary>O Windows grava os nomes com as letras deslocadas em 13 posições.</summary>
    internal static string Decode(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
            span[i] = source[i] switch { >= 'a' and <= 'z' and var c => (char)('a' + (c - 'a' + 13) % 26), >= 'A' and <= 'Z' and var c => (char)('A' + (c - 'A' + 13) % 26), var c => c };
    });

    private static string Resolve(string target)
    {
        var end = target.IndexOf('}');
        return target.StartsWith('{') && end > 0 && Guid.TryParse(target[..(end + 1)], out var id) && WindowsLocations.KnownFolder(id) is { } folder ? folder + target[(end + 1)..] : target;
    }

    /// <summary>
    /// Abre o desinstalador do próprio programa e espera ele terminar. Nada é apagado pelo T9Boost. O comando é relido do registro nesta hora,
    /// e "removido" significa que o Windows deixou de listar o programa.
    /// </summary>
    public static async Task<UninstallResult> UninstallAsync(InstalledProgram program, CancellationToken cancellation)
    {
        if (Find(program.Id) is not { } current || current.Name != program.Name) return new(program.Name, true, "O programa já não estava instalado");
        ProcessStartInfo start;
        if (CommandLine.MsiProduct(current.Uninstaller) is { } product)
            start = new(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/X" + product);
        else if (CommandLine.TrySplit(current.Uninstaller, File.Exists, out var file, out var arguments))
            start = new(file, arguments) { WorkingDirectory = Path.GetDirectoryName(file) };
        else
            return new(program.Name, false, "O desinstalador do programa não foi encontrado. Tente pelas Configurações do Windows");

        start.UseShellExecute = true; // Permite que o desinstalador peça administrador por conta própria.
        try
        {
            using var process = Process.Start(start);
            if (process is not null) await WaitTreeAsync((uint)process.Id, () => Find(program.Id) is null, cancellation).ConfigureAwait(false);
        }
        catch (Win32Exception e)
        {
            LocalLog.Warn($"Desinstalador de {program.Name}: {e.Message}");
            return new(program.Name, false, e.NativeErrorCode == 1223 ? "A autorização de administrador não foi concedida" : "O desinstalador não abriu");
        }

        return Find(program.Id) is null ? new(program.Name, true, null) : new(program.Name, false, "O desinstalador foi fechado e o programa continua instalado");
    }

    /// <summary>Muitos desinstaladores se copiam para outra pasta e continuam em outro processo; por isso os descendentes também são esperados.</summary>
    internal static async Task WaitTreeAsync(uint root, Func<bool> removed, CancellationToken cancellation)
    {
        var known = new Dictionary<uint, long>();
        var idle = 0;
        Stopwatch? gone = null;
        while (idle < 3)
        {
            var all = ProcessProbe.Relations();
            if (known.Count == 0 && all.FirstOrDefault(p => p.Id == root) is { Id: not 0 } first) known[root] = first.Created;
            known.TryAdd(root, 0);
            for (var added = true; added;)
            {
                added = false;
                foreach (var p in all)
                    if (!known.ContainsKey(p.Id) && known.TryGetValue(p.Parent, out var born) && p.Created >= born) added |= known.TryAdd(p.Id, p.Created);
            }

            idle = all.Any(p => known.TryGetValue(p.Id, out var born) && (born == 0 || born == p.Created)) ? 0 : idle + 1;
            // Um desinstalador pode abrir uma página de despedida no navegador, que ficaria aberta indefinidamente.
            if (removed())
            {
                gone ??= Stopwatch.StartNew();
                if (gone.Elapsed > TimeSpan.FromSeconds(15)) return;
            }

            await Task.Delay(500, cancellation).ConfigureAwait(false);
        }
    }
}
