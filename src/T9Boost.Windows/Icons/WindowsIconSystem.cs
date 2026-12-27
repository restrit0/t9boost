using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Icons;

namespace T9Boost.Windows.Icons;

/// <summary>Só o registro do próprio usuário é alterado: não pede administrador e não toca nos arquivos do Windows.</summary>
public sealed unsafe partial class WindowsIconSystem : IIconSystem
{
    private const int TypeName = 20, AssociationsChanged = 0x08000000, Flush = 0x1000;

    public IconValue? Read(IconSlot slot)
    {
        using var key = Registry.CurrentUser.OpenSubKey(slot.Key);
        return key?.GetValue(slot.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text ? new(text, key.GetValueKind(slot.Name) == RegistryValueKind.ExpandString) : null;
    }

    public void Write(IconSlot slot, IconValue? value)
    {
        try
        {
            if (value is not null)
            {
                using var key = Registry.CurrentUser.CreateSubKey(slot.Key);
                key.SetValue(slot.Name, value.Text, value.Expand ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                return;
            }

            using (var key = Registry.CurrentUser.OpenSubKey(slot.Key, writable: true)) key?.DeleteValue(slot.Name, throwOnMissingValue: false);
            Prune(slot.Key);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new InvalidOperationException("O Windows não deixou trocar os ícones neste usuário.", e);
        }
    }

    /// <summary>Retira as chaves que ficaram vazias, sem passar das que são do Windows.</summary>
    private static void Prune(string path)
    {
        while (path.StartsWith(IconCatalog.Classes, StringComparison.Ordinal) || path.StartsWith(IconCatalog.Objects, StringComparison.Ordinal))
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path))
                if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
            Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
            path = path[..path.LastIndexOf('\\')];
        }
    }

    public IReadOnlyList<(char Letter, DriveKind Kind)> Drives()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)![0];
        return [.. DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => (char.ToUpperInvariant(d.Name[0]), char.ToUpperInvariant(d.Name[0]) == system ? DriveKind.System : d.DriveType == DriveType.Removable ? DriveKind.Removable : DriveKind.Fixed))];
    }

    public string? TypeOf(string extension)
    {
        var length = 260u;
        var buffer = new char[length];
        if (AssocQueryString(0, TypeName, extension, null, buffer, ref length) != 0 || length <= 1) return null;
        var type = new string(buffer, 0, (int)length - 1);
        using var application = Registry.ClassesRoot.OpenSubKey($@"{type}\Application");
        return IconCatalog.IsWindowsType(type, application?.GetValue("AppUserModelID") as string) ? type : null;
    }

    public IReadOnlyList<int> ExplorerIcons()
    {
        var groups = ExplorerGroups();
        if (groups.Count == 0) return [];
        // O botão da barra pede o primeiro ícone. O registro diz se esta versão do Windows usa outro.
        var numbers = new HashSet<int> { groups[0] };
        using var key = Registry.ClassesRoot.OpenSubKey(@"CLSID\{52205FD8-5DFB-447D-801A-D0B52F2E83E1}\DefaultIcon");
        if ((key?.GetValue("") as string)?.Trim('"') is { } text && text.Contains("explorer.exe", StringComparison.OrdinalIgnoreCase) && int.TryParse(text.Split(',')[^1], out var index))
        {
            if (index < 0 && groups.Contains(-index)) numbers.Add(-index);
            else if (index >= 0 && index < groups.Count) numbers.Add(groups[index]);
        }

        numbers.Remove(0);
        return [.. numbers.Order()];
    }

    /// <summary>Os ícones de explorer.exe, na ordem do arquivo, lido só como dados. Um que tenha nome no lugar do número aparece como 0.</summary>
    public static IReadOnlyList<int> ExplorerGroups()
    {
        const uint asData = 0x2;
        const nint groupIcon = 14;
        var found = new List<int>();
        var file = LoadLibraryEx(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 0, asData);
        if (file == 0) return found;
        var handle = GCHandle.Alloc(found);
        _ = EnumResourceNames(file, groupIcon, &Found, GCHandle.ToIntPtr(handle));
        handle.Free();
        _ = FreeLibrary(file);
        return found;
    }

    [UnmanagedCallersOnly]
    private static int Found(nint module, nint type, nint name, nint list)
    {
        ((List<int>)GCHandle.FromIntPtr(list).Target!).Add(name >> 16 == 0 ? (int)name : 0);
        return 1;
    }

    public void Refresh() => SHChangeNotify(AssociationsChanged, Flush, 0, 0);

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(uint flags, int text, string association, string? extra, [Out] char[] result, ref uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial int FreeLibrary(nint module);

    [LibraryImport("kernel32.dll", EntryPoint = "EnumResourceNamesW")]
    private static partial int EnumResourceNames(nint module, nint type, delegate* unmanaged<nint, nint, nint, nint, int> found, nint state);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int happened, uint flags, nint first, nint second);
}
