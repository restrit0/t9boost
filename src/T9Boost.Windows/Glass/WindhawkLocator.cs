using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>Um Windhawk encontrado no computador, com os locais lidos dos próprios arquivos de configuração dele.</summary>
/// <param name="EngineData">Pasta de dados do motor, onde ficam módulos e situação.</param>
/// <param name="RegistryKey">Chave em HKLM do Windhawk instalado; nulo quando as configurações ficam em arquivos.</param>
public sealed record WindhawkInstall(string Root, Version Version, string EngineData, string CompilerPath, string? RegistryKey)
{
    public string Executable => Path.Combine(Root, "windhawk.exe");
    public bool IsPortable => RegistryKey is null;

    internal IGlassModuleStore Store => RegistryKey is null ? new IniModuleStore(EngineData) : new RegistryModuleStore(EngineData, RegistryKey);
}

/// <summary>Descobre se já existe um Windhawk do usuário. Nada é alterado aqui.</summary>
public static class WindhawkLocator
{
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\Windhawk";

    /// <summary>O tipo do processador do Windows, e não o do T9Boost, que pode estar em emulação.</summary>
    public static bool IsArm64 => RuntimeInformation.OSArchitecture == Architecture.Arm64;

    /// <summary>A instalação comum registra um serviço; o caminho dele aponta para a pasta do programa.</summary>
    public static WindhawkInstall? FindInstalled()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
        if (key?.GetValue("ImagePath") is not string command) return null;
        var path = Environment.ExpandEnvironmentVariables(command).Trim();
        path = path.StartsWith('"') ? path[1..].Split('"')[0] : path.Split(" -", 2)[0];
        return Read(Path.GetDirectoryName(path)) is { IsPortable: false } found ? found : null;
    }

    /// <summary>Windhawk portátil do usuário que esteja aberto agora.</summary>
    public static WindhawkInstall? FindPortable(string ownRoot) =>
        RunningPaths().Where(p => !PathGuard.IsInside(p, ownRoot)).Select(p => Read(Path.GetDirectoryName(p))).FirstOrDefault(i => i is { IsPortable: true });

    public static WindhawkInstall? Read(string? root)
    {
        try
        {
            if (root is null || !File.Exists(Path.Combine(root, "windhawk.exe")) || !File.Exists(Path.Combine(root, "windhawk.ini"))) return null;
            var app = IniDocument.Parse(File.ReadAllText(Path.Combine(root, "windhawk.ini")));
            if (Resolve(root, app.Get("Storage", "EnginePath")) is not { } engine || Resolve(root, app.Get("Storage", "CompilerPath")) is not { } compiler) return null;
            var settings = IniDocument.Parse(File.ReadAllText(Path.Combine(engine, "engine.ini")));
            if (Resolve(engine, settings.Get("Storage", "AppDataPath")) is not { } data) return null;
            var info = FileVersionInfo.GetVersionInfo(Path.Combine(root, "windhawk.exe"));
            var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
            if (settings.Get("Storage", "Portable") == "1") return new(root, version, data, compiler, null);
            var registry = settings.Get("Storage", "RegistryKey") ?? "";
            foreach (var prefix in new[] { @"HKEY_LOCAL_MACHINE\", @"HKLM\" })
                if (registry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return new(root, version, data, compiler, registry[prefix.Length..]);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LocalLog.Error("Leitura do Windhawk existente.", e);
            return null;
        }
    }

    /// <summary>Caminhos dos Windhawk abertos, inclusive o do serviço.</summary>
    internal static IReadOnlyList<string> RunningPaths()
    {
        var processes = Process.GetProcessesByName("windhawk");
        try
        {
            return [.. processes.Select(p => ProcessProbe.PathOf((uint)p.Id)).OfType<string>()];
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    /// <summary>Processos do Windhawk pelo nome. O do serviço pertence ao sistema, e o caminho dele não é visível a um usuário comum.</summary>
    internal static HashSet<int> RunningIds()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("windhawk"))
            using (process) ids.Add(process.Id);
        return ids;
    }

    // Mesma regra do Windhawk: variáveis de ambiente e caminhos relativos à pasta do arquivo de configuração.
    private static string? Resolve(string folder, string? value) => string.IsNullOrEmpty(value) ? null : Path.GetFullPath(Path.Combine(folder, Environment.ExpandEnvironmentVariables(value)));
}
