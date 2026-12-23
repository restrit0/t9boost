using System.IO.Enumeration;

namespace T9Boost.Core.Files;

public readonly record struct DirectoryItem(string Name, FileAttributes Attributes, long Length, DateTime CreatedUtc, DateTime ModifiedUtc, DateTime AccessedUtc)
{
    public bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;
    public bool IsReparsePoint => (Attributes & FileAttributes.ReparsePoint) != 0;
}

/// <summary>Lê uma pasta em uma única passagem, sem abrir arquivos (e portanto sem alterar a data de último acesso).</summary>
public static class DirectoryReader
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
        BufferSize = 64 * 1024,
    };

    /// <returns>Falso quando a pasta não pôde ser lida (sem permissão, removida durante a análise etc.).</returns>
    public static bool TryRead(string directory, List<DirectoryItem> items)
    {
        items.Clear();
        try
        {
            items.AddRange(new FileSystemEnumerable<DirectoryItem>(directory, static (ref FileSystemEntry e) => new DirectoryItem(
                e.FileName.ToString(), e.Attributes, e.IsDirectory ? 0 : e.Length,
                e.CreationTimeUtc.UtcDateTime, e.LastWriteTimeUtc.UtcDateTime, e.LastAccessTimeUtc.UtcDateTime), Options));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            items.Clear();
            return false;
        }
    }
}
