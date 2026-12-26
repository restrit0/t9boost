using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Desktop;

/// <param name="Id">Identificação na pasta de aplicativos do Windows, a mesma lista do menu Iniciar.</param>
public sealed record InstalledApp(string Name, string Id)
{
    /// <summary>Endereço aceito pelo Windows para abrir e para obter o ícone.</summary>
    public string Address => @"shell:AppsFolder\" + Id;
}

/// <summary>Aplicativos do menu Iniciar, dos comuns aos da Loja. Use fora da linha da interface.</summary>
public static partial class InstalledApps
{
    private static readonly Guid Folder = new("94f60519-2850-4924-aa5a-d15e84868039");

    public static IReadOnlyList<InstalledApp> Read()
    {
        var apps = new List<InstalledApp>();
        if (SHCreateItemFromParsingName("shell:AppsFolder", 0, typeof(IShellItem).GUID, out var root) < 0 || root is null
            || root.BindToHandler(0, Folder, typeof(IEnumShellItems).GUID, out var created) < 0 || created is not IEnumShellItems items)
        {
            LocalLog.Info("A lista de aplicativos do Windows não pôde ser lida.");
            return apps;
        }

        while (items.Next(1, out var item, out var read) == 0 && read == 1 && item is not null)
            if (Text(item, 0) is { Length: > 0 } name && Text(item, unchecked((int)0x80018001)) is { Length: > 0 } id) apps.Add(new(name, id));
        return apps;
    }

    private static string? Text(IShellItem item, int kind)
    {
        if (item.GetDisplayName(kind, out var text) < 0) return null;
        var value = Marshal.PtrToStringUni(text);
        Marshal.FreeCoTaskMem(text);
        return value;
    }

    [GeneratedComInterface, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    internal partial interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid id, [MarshalAs(UnmanagedType.Interface)] out object? created);
        [PreserveSig] int GetParent(out IShellItem? parent);
        [PreserveSig] int GetDisplayName(int kind, out nint name);
    }

    [GeneratedComInterface, Guid("70629033-e363-4a28-a567-0db78006e6d7")]
    internal partial interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem? item, out uint read);
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid id, out IShellItem? item);
}
