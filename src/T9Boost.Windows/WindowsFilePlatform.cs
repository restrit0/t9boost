using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using T9Boost.Core.Files;

namespace T9Boost.Windows;

/// <summary>Implementação NTFS das operações de arquivo: links, identidade física, volumes, fluxos alternativos e permissões.</summary>
public sealed unsafe class WindowsFilePlatform : IFilePlatform
{
    public string? ResolveFinalPath(string path)
    {
        using var handle = Open(path);
        if (handle.IsInvalid) return null;
        var buffer = new char[32768];
        fixed (char* p = buffer)
        {
            var length = Native.GetFinalPathNameByHandle(handle, p, (uint)buffer.Length, 0);
            if (length == 0 || length >= buffer.Length) return null;
            var final = new string(p, 0, (int)length);
            return final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + final[8..]
                : final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..]
                : final;
        }
    }

    public FileIdentity? GetIdentity(string path)
    {
        using var handle = Open(path);
        if (handle.IsInvalid || !Native.GetFileInformationByHandle(handle, out var info)) return null;
        return new FileIdentity(info.VolumeSerial, ((ulong)info.IndexHigh << 32) | info.IndexLow, (int)info.Links);
    }

    public bool AreOnSameVolume(string path, string otherPath) => string.Equals(Volume(path), Volume(otherPath), StringComparison.OrdinalIgnoreCase);

    public long GetAvailableSpace(string path) =>
        Native.GetDiskFreeSpaceEx(Volume(path), out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : throw new IOException($"Espaço livre indisponível: {path}", Marshal.GetHRForLastWin32Error());

    public void CopyAlternateStreams(string source, string destination)
    {
        var search = Native.FindFirstStream(Native.Extended(source), 0, out var data, 0);
        if (search == -1) return; // Volume sem suporte a fluxos (FAT) ou arquivo sem dados.
        try
        {
            do
            {
                var name = Native.Text(data.Name); // Formato ":nome:$DATA"; o conteúdo principal é "::$DATA".
                if (name is "::$DATA" || !name.EndsWith(":$DATA", StringComparison.Ordinal)) continue;
                var stream = name[..^6];
                try
                {
                    using var input = new FileStream(source + stream, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var output = new FileStream(destination + stream, FileMode.Create, FileAccess.Write);
                    input.CopyTo(output);
                    output.Flush(true);
                }
                catch (Exception e) when (stream == ":Zone.Identifier" && e is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // Destino sem fluxos alternativos (exFAT): a marca de origem é auxiliar e não impede a cópia.
                    Core.Common.LocalLog.Warn($"Marca de origem não preservada: {source}");
                }
            }
            while (Native.FindNextStream(search, out data));
        }
        finally
        {
            Native.FindClose(search);
        }
    }

    public void CreatePrivateDirectory(string path)
    {
        if (Directory.Exists(path)) return;
        var parent = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WindowsIdentity.GetCurrent().User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).Create(security);
    }

    public IDisposable BeginBackgroundWork()
    {
        // Prioridade de fundo também reduz a prioridade de disco, evitando disputar com jogos e aplicativos.
        return Native.SetThreadPriority(Native.GetCurrentThread(), Native.ThreadModeBackgroundBegin) ? new BackgroundMode() : new BackgroundMode { Inactive = true };
    }

    private static SafeFileHandle Open(string path) =>
        Native.CreateFile(Native.Extended(path), 0, 7, 0, 3, Native.FileFlagBackupSemantics, 0);

    private static string Volume(string path)
    {
        var buffer = new char[1024];
        fixed (char* p = buffer)
            return Native.GetVolumePathName(Native.Extended(path), p, (uint)buffer.Length)
                ? Native.Text(p).Replace(@"\\?\", "")
                : throw new IOException($"Volume não identificado: {path}", Marshal.GetHRForLastWin32Error());
    }

    private sealed class BackgroundMode : IDisposable
    {
        public bool Inactive { get; init; }

        public void Dispose()
        {
            if (!Inactive) Native.SetThreadPriority(Native.GetCurrentThread(), Native.ThreadModeBackgroundEnd);
        }
    }
}
