using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Icons;

namespace T9Boost.Windows.Icons;

/// <summary>Só o registro do próprio usuário é alterado: não pede administrador e não toca nos arquivos do Windows.</summary>
public sealed unsafe partial class WindowsIconSystem : IIconSystem
{
    private const nint GroupIcon = 14;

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

    /// <summary>
    /// O botão da barra pede o primeiro ícone de explorer.exe. Quando ele é identificado por um nome, o módulo usa o primeiro da nossa biblioteca,
    /// seja qual for o número: vale um que o Windows não use. Os outros com o mesmo desenho entram junto.
    /// </summary>
    public IReadOnlyList<int> ExplorerIcons()
    {
        var groups = ExplorerGroups();
        if (groups.Count == 0) return [];
        var (first, drawing) = groups[0];
        var numbers = groups.Where(g => g.Number > 0 && g.Drawing == drawing).Select(g => g.Number).ToHashSet();
        if (first == 0) numbers.Add(Enumerable.Range(1, groups.Count + 1).First(n => groups.All(g => g.Number != n)));
        return [.. numbers.Order()];
    }

    /// <summary>Os ícones de explorer.exe, na ordem do arquivo, lido só como dados: o número, ou 0 quando há um nome no lugar, e o que identifica o desenho.</summary>
    public static IReadOnlyList<(int Number, string Drawing)> ExplorerGroups()
    {
        const uint asData = 0x2;
        var found = new List<(int, string)>();
        var file = LoadLibraryEx(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 0, asData);
        if (file == 0) return found;
        var handle = GCHandle.Alloc(found);
        _ = EnumResourceNames(file, GroupIcon, &Found, GCHandle.ToIntPtr(handle));
        handle.Free();
        _ = FreeLibrary(file);
        return found;
    }

    [UnmanagedCallersOnly]
    private static int Found(nint module, nint type, nint name, nint list)
    {
        const int header = 6, entry = 14, identifier = 2;
        var resource = FindResource(module, name, GroupIcon);
        var data = resource == 0 ? 0 : LockResource(LoadResource(module, resource));
        var content = data == 0 ? [] : new ReadOnlySpan<byte>((void*)data, (int)SizeofResource(module, resource));
        // Tamanhos, cores e bytes de cada imagem, sem o número interno dela: iguais só no mesmo desenho.
        var drawing = new System.Text.StringBuilder();
        for (var i = header; i + entry <= content.Length; i += entry) drawing.Append(Convert.ToHexString(content.Slice(i, entry - identifier)));
        ((List<(int, string)>)GCHandle.FromIntPtr(list).Target!).Add((name >> 16 == 0 ? (int)name : 0, drawing.ToString()));
        return 1;
    }

    public void Refresh() => SHChangeNotify(AssociationsChanged, Flush, 0, 0);

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(uint flags, int text, string association, string? extra, [Out] char[] result, ref uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32.dll")]
    private static partial int FreeLibrary(nint module);

    [LibraryImport("kernel32.dll", EntryPoint = "FindResourceW")]
    private static partial nint FindResource(nint module, nint name, nint type);

    [LibraryImport("kernel32.dll")]
    private static partial nint LoadResource(nint module, nint resource);

    [LibraryImport("kernel32.dll")]
    private static partial nint LockResource(nint data);

    [LibraryImport("kernel32.dll")]
    private static partial uint SizeofResource(nint module, nint resource);

    [LibraryImport("kernel32.dll", EntryPoint = "EnumResourceNamesW")]
    private static partial int EnumResourceNames(nint module, nint type, delegate* unmanaged<nint, nint, nint, nint, int> found, nint state);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int happened, uint flags, nint first, nint second);
}
