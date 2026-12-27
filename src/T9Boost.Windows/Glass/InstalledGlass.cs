using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>
/// Mudanças no Windhawk instalado pelo usuário, que ficam em HKLM. As escritas só acontecem no processo administrativo, que descobre
/// sozinho onde o Windhawk está e só mexe nos módulos que ele mesmo criou.
/// </summary>
public static class InstalledGlass
{
    private const string ParentKey = @"SOFTWARE\T9Boost", OwnKey = ParentKey + @"\WindowsGlass", CreatedName = "Modulos";

    /// <summary>Módulos criados pelo T9Boost neste Windhawk. A lista fica protegida: só um administrador a altera.</summary>
    public static IReadOnlyList<string> Created
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(OwnKey);
            return key?.GetValue(CreatedName) as string[] is { } ids ? [.. ids.Where(id => GlassCatalog.Find(id) is not null)] : [];
        }
        private set
        {
            if (value.Count == 0)
            {
                Registry.LocalMachine.DeleteSubKeyTree(OwnKey, throwOnMissingSubKey: false);
                using (var parent = Registry.LocalMachine.OpenSubKey(ParentKey))
                    if (parent is null or not { SubKeyCount: 0, ValueCount: 0 }) return;
                Registry.LocalMachine.DeleteSubKey(ParentKey, throwOnMissingSubKey: false);
                return;
            }

            using var key = Registry.LocalMachine.CreateSubKey(OwnKey);
            key.SetValue(CreatedName, value.ToArray(), RegistryValueKind.MultiString);
        }
    }

    public static async Task ApplyAsync(IReadOnlyList<string> tokens, HttpClient http, IProgress<string>? progress, CancellationToken cancellation)
    {
        var plans = GlassPlan.FromTokens(tokens) ?? throw new GlassException("Pedido inválido.");
        if (WindhawkLocator.FindInstalled() is not { } install || !GlassCatalog.Supports(install.Version)) throw new GlassException("O Windhawk instalado não foi encontrado ou tem uma versão ainda não compatível.");
        var created = Created.Where(id => !install.Store.Exists(id) || install.Store.IsOurs(id)).ToList();
        var wanted = plans.Where(p => created.Contains(p.Module.Id) || !install.Store.Exists(p.Module.Id)).ToList();
        progress?.Report("Instalando componentes necessários...");
        var missing = await new GlassFiles(http).PrepareModulesAsync(install.EngineData, install.CompilerPath, wanted.Select(p => p.Module), cancellation).ConfigureAwait(false);
        if (missing.Count > 0) wanted = [.. (missing.Contains(GlassCatalog.TaskbarSize) ? GlassPlan.FromTokens(tokens, resized: false)! : plans).Where(p => !missing.Contains(p.Module) && wanted.Any(x => x.Module == p.Module))];
        // Registrado antes de criar: uma interrupção nunca deixa um módulo sem dono conhecido.
        Created = [.. created.Union(wanted.Select(p => p.Module.Id))];
        foreach (var plan in wanted) install.Store.Write(plan);
        foreach (var id in created.Where(id => wanted.All(p => p.Module.Id != id))) Delete(install, id);
    }

    public static void Remove()
    {
        var created = Created;
        if (WindhawkLocator.FindInstalled() is { } install)
            foreach (var id in created) Delete(install, id);
        Created = [];
    }

    private static void Delete(WindhawkInstall install, string id)
    {
        if (install.Store.IsOurs(id)) install.Store.Delete(id);
        GlassFiles.DeleteModule(install.EngineData, GlassCatalog.Find(id)!);
        Created = [.. Created.Where(c => c != id)];
    }
}
