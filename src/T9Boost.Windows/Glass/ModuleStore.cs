using System.Globalization;
using Microsoft.Win32;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>Onde um Windhawk guarda a lista de módulos e as configurações deles. O motor percebe mudanças sozinho, sem reiniciar nada.</summary>
internal interface IGlassModuleStore
{
    string EngineData { get; }
    bool Exists(string id);

    /// <summary>O módulo existe e ainda é o que o T9Boost colocou.</summary>
    bool IsOurs(string id);
    void Write(GlassModulePlan plan, bool disabled = false);
    void SetDisabled(string id, bool disabled);
    void Delete(string id);
}

internal static class ModuleConfiguration
{
    /// <summary>Nomes e valores da versão 1.7.3, conferidos no código-fonte do Windhawk.</summary>
    public static IReadOnlyList<GlassSetting> For(GlassModule module, bool disabled, long changed) =>
    [
        new("LibraryFileName", module.FileName), new("Disabled", disabled ? "1" : "0", true), new("LoggingEnabled", "0", true), new("DebugLoggingEnabled", "0", true),
        new("Include", string.Join('|', module.Processes)), new("Exclude", ""), new("IncludeCustom", ""), new("ExcludeCustom", ""),
        new("IncludeExcludeCustomOnly", "0", true), new("PatternsMatchCriticalSystemProcesses", "0", true), new("Architecture", "x86-64"), new("Version", module.Version),
        new("SettingsChangeTime", changed.ToString(CultureInfo.InvariantCulture), true),
    ];

    /// <summary>O motor só relê as configurações quando este número muda.</summary>
    public static long NextChange(string? previous) => Math.Max(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), long.TryParse(previous, CultureInfo.InvariantCulture, out var last) ? last + 1 : 0);

    public static long LastChange(string? previous) => long.TryParse(previous, CultureInfo.InvariantCulture, out var last) ? last : 0;

    /// <summary>Desliga a contagem de uso que os módulos enviam aos autores, pelo valor previsto no código deles.</summary>
    public const string StatisticsName = "statsTimerLastTime";
}

/// <summary>Windhawk portátil: um arquivo INI por módulo.</summary>
internal sealed class IniModuleStore(string engineData) : IGlassModuleStore
{
    public string EngineData => engineData;
    private string FileOf(string id) => Path.Combine(engineData, "Mods", id + ".ini");

    public bool Exists(string id) => File.Exists(FileOf(id));
    public bool IsOurs(string id) => Exists(id) && GlassModule.IsOurs(Read(id).Get("Mod", "LibraryFileName"));

    public void Write(GlassModulePlan plan, bool disabled = false)
    {
        var id = plan.Module.Id;
        var previous = Exists(id) ? Read(id) : null;
        Save(Path.Combine(engineData, "ModsWritable", id + ".ini"), new IniDocument().Add("LocalStorage", [new(ModuleConfiguration.StatisticsName, new string('F', 16))]), overwrite: false);
        // Um módulo que continua igual não é gravado: o motor não relê à toa.
        if (previous is not null && Compose(ModuleConfiguration.LastChange(previous.Get("Mod", "SettingsChangeTime"))).ToString() == previous.ToString()) return;
        Save(FileOf(id), Compose(ModuleConfiguration.NextChange(previous?.Get("Mod", "SettingsChangeTime"))));

        IniDocument Compose(long changed) => new IniDocument().Add("Mod", Pairs(ModuleConfiguration.For(plan.Module, disabled, changed))).Add("Settings", Pairs(plan.Settings));
    }

    public void SetDisabled(string id, bool disabled)
    {
        if (!Exists(id)) return;
        // Troca apenas esta linha: o restante do arquivo continua como está.
        var lines = Patiently(FileOf(id), () => File.ReadAllText(FileOf(id))).Split("\r\n");
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].StartsWith("Disabled=", StringComparison.OrdinalIgnoreCase)) lines[i] = disabled ? "Disabled=1" : "Disabled=0";
        Save(FileOf(id), string.Join("\r\n", lines));
    }

    public void Delete(string id)
    {
        Patiently(FileOf(id), () => File.Delete(FileOf(id)));
        var writable = Path.Combine(engineData, "ModsWritable", id + ".ini");
        Patiently(writable, () => File.Delete(writable));
    }

    internal static void Save(string file, IniDocument document, bool overwrite = true)
    {
        if (overwrite || !File.Exists(file)) Save(file, document.ToString());
    }

    private IniDocument Read(string id) => IniDocument.Parse(Patiently(FileOf(id), () => File.ReadAllText(FileOf(id))));
    private static IEnumerable<KeyValuePair<string, string>> Pairs(IEnumerable<GlassSetting> settings) => settings.Select(s => new KeyValuePair<string, string>(s.Name, s.Value));

    // Troca de uma vez: o motor lê o arquivo assim que ele muda e não pode encontrar metade.
    private static void Save(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".novo";
        File.WriteAllText(temporary, text, IniDocument.Encoding);
        try
        {
            Patiently(file, () => File.Move(temporary, file, overwrite: true));
        }
        catch (Exception e) when (IsInUse(e) && File.Exists(file))
        {
            // Um leitor que não solta o arquivo impede a troca, mas não a gravação. O motor lê de novo quando ela termina.
            Patiently(file, () => Overwrite(file, text));
            File.Delete(temporary);
        }
    }

    private static void Overwrite(string file, string text)
    {
        byte[] content = [.. IniDocument.Encoding.GetPreamble(), .. IniDocument.Encoding.GetBytes(text)];
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        stream.Write(content);
        stream.SetLength(content.Length);
    }

    private static bool IsInUse(Exception e) => e is UnauthorizedAccessException or IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) };

    private static void Patiently(string file, Action action) => Patiently(file, () => { action(); return true; });

    /// <summary>O motor abre estes arquivos por instantes ao notar uma mudança, e o Windows recusa a troca enquanto isso. Uma recusa que dura vem de um painel congelado ou é um erro de verdade.</summary>
    private static T Patiently<T>(string file, Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception e) when (attempt < 30 && IsInUse(e))
            {
                if (attempt == 15) FrozenPanels.Release(file);
                Thread.Sleep(100);
            }
        }
    }
}

/// <summary>Windhawk instalado: chaves em HKLM. Leitura livre; escrita somente pelo processo administrativo.</summary>
internal sealed class RegistryModuleStore(string engineData, string registryKey) : IGlassModuleStore
{
    public string EngineData => engineData;
    private string KeyOf(string id) => $@"{registryKey}\Mods\{id}";

    public bool Exists(string id)
    {
        using var key = Registry.LocalMachine.OpenSubKey(KeyOf(id));
        return key is not null;
    }

    public bool IsOurs(string id)
    {
        using var key = Registry.LocalMachine.OpenSubKey(KeyOf(id));
        return GlassModule.IsOurs(key?.GetValue("LibraryFileName") as string);
    }

    public void Write(GlassModulePlan plan, bool disabled = false)
    {
        var id = plan.Module.Id;
        using (var writable = Registry.LocalMachine.CreateSubKey($@"{registryKey}\ModsWritable\{id}\LocalStorage"))
            if (writable.GetValue(ModuleConfiguration.StatisticsName) is null) writable.SetValue(ModuleConfiguration.StatisticsName, Enumerable.Repeat((byte)0xFF, 8).ToArray(), RegistryValueKind.Binary);
        using var key = Registry.LocalMachine.CreateSubKey(KeyOf(id));
        var previous = key.GetValue("SettingsChangeTime")?.ToString();
        // Desligado enquanto as configurações são trocadas: o motor não vê uma combinação de antigas e novas.
        key.SetValue("Disabled", 1, RegistryValueKind.DWord);
        key.DeleteSubKeyTree("Settings", throwOnMissingSubKey: false);
        using (var settings = key.CreateSubKey("Settings")) Set(settings, plan.Settings);
        Set(key, ModuleConfiguration.For(plan.Module, disabled, ModuleConfiguration.NextChange(previous)).OrderBy(s => s.Name == "Disabled"));
    }

    public void SetDisabled(string id, bool disabled)
    {
        using var key = Registry.LocalMachine.OpenSubKey(KeyOf(id), writable: true);
        key?.SetValue("Disabled", disabled ? 1 : 0, RegistryValueKind.DWord);
    }

    public void Delete(string id)
    {
        Registry.LocalMachine.DeleteSubKeyTree(KeyOf(id), throwOnMissingSubKey: false);
        Registry.LocalMachine.DeleteSubKeyTree($@"{registryKey}\ModsWritable\{id}", throwOnMissingSubKey: false);
    }

    private static void Set(RegistryKey key, IEnumerable<GlassSetting> settings)
    {
        foreach (var setting in settings)
            if (setting.IsNumber) key.SetValue(setting.Name, unchecked((int)long.Parse(setting.Value, CultureInfo.InvariantCulture)), RegistryValueKind.DWord);
            else key.SetValue(setting.Name, setting.Value, RegistryValueKind.String);
    }
}
