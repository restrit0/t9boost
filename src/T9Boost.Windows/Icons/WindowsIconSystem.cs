using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Icons;

namespace T9Boost.Windows.Icons;

/// <summary>Só o registro do próprio usuário é alterado: não pede administrador e não toca nos arquivos do Windows.</summary>
public sealed partial class WindowsIconSystem : IIconSystem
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

    public void Refresh() => SHChangeNotify(AssociationsChanged, Flush, 0, 0);

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(uint flags, int text, string association, string? extra, [Out] char[] result, ref uint length);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int happened, uint flags, nint first, nint second);
}
