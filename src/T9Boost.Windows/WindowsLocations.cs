using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Files;

namespace T9Boost.Windows;

/// <summary>Descobre as pastas do computador pelas APIs oficiais, respeitando redirecionamentos feitos pelo usuário.</summary>
public static class WindowsLocations
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static SystemLocations Discover(IFilePlatform platform)
    {
        string Folder(Environment.SpecialFolder folder) => Resolve(Environment.GetFolderPath(folder));
        string Resolve(string path) => path.Length == 0 ? "" : platform.ResolveFinalPath(path) ?? path;

        var profile = Folder(Environment.SpecialFolder.UserProfile);
        var personal = new List<PersonalFolder>();
        void Add(string name, string? path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && !personal.Any(p => PathGuard.Comparer.Equals(p.Path, path))) personal.Add(new(name, path));
        }

        Add("Downloads", Resolve(KnownFolder(DownloadsId) ?? Path.Combine(profile, "Downloads")));
        Add("Área de Trabalho", Folder(Environment.SpecialFolder.DesktopDirectory));
        Add("Documentos", Folder(Environment.SpecialFolder.MyDocuments));
        Add("Imagens", Folder(Environment.SpecialFolder.MyPictures));
        Add("Vídeos", Folder(Environment.SpecialFolder.MyVideos));
        Add("Músicas", Folder(Environment.SpecialFolder.MyMusic));

        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory)!;
        var critical = new List<string>
        {
            Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(profile, "AppData"), Path.Combine(systemDrive, "Recovery"), Path.Combine(systemDrive, "$WinREAgent"),
        };
        // Perfis de outras pessoas nunca são analisados.
        var usersRoot = Path.GetDirectoryName(profile);
        if (usersRoot is not null)
        {
            try
            {
                critical.AddRange(Directory.GetDirectories(usersRoot).Where(d => !PathGuard.Comparer.Equals(d, profile)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sem permissão de listagem também não haverá acesso aos perfis.
            }
        }

        return new SystemLocations
        {
            WindowsDirectory = Folder(Environment.SpecialFolder.Windows),
            UserProfile = profile,
            LocalAppData = Folder(Environment.SpecialFolder.LocalApplicationData),
            RoamingAppData = Folder(Environment.SpecialFolder.ApplicationData),
            ProgramData = Folder(Environment.SpecialFolder.CommonApplicationData),
            TempDirectory = Resolve(Path.TrimEndingDirectorySeparator(Path.GetTempPath())),
            CriticalDirectories = [.. critical.Where(c => c.Length > 0).Distinct(PathGuard.Comparer)],
            CloudDirectories = [.. CloudFolders(profile).Select(Resolve).Where(c => c.Length > 3).Distinct(PathGuard.Comparer)],
            PersonalFolders = personal,
        };
    }

    public static CleaningEnvironment CleaningEnvironment(SystemLocations l) => new(l.WindowsDirectory, l.ProgramData, l.LocalAppData, l.RoamingAppData, l.TempDirectory, Path.GetPathRoot(l.WindowsDirectory)!);

    /// <summary>
    /// Informa se o NTFS está atualizando a data de último acesso. Por padrão o Windows 11 a desativa em volumes de sistema grandes.
    /// </summary>
    public static bool IsLastAccessReliable()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
            // Bits baixos: 0 e 2 = atualização ativa; 1 e 3 = desativada. O bit alto indica apenas quem gerencia.
            return key?.GetValue("NtfsDisableLastAccessUpdate") is int value && (value & 0x3) is 0 or 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public static string? KnownFolder(Guid id)
    {
        if (Native.SHGetKnownFolderPath(id, 0, 0, out var pointer) != 0) return null;
        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    private static IEnumerable<string> CloudFolders(string profile)
    {
        foreach (var variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path) yield return path;

        using (var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts"))
            foreach (var account in accounts?.GetSubKeyNames() ?? [])
            {
                using var key = accounts!.OpenSubKey(account);
                if (key?.GetValue("UserFolder") is string folder) yield return folder;
            }

        // Provedores que usam a API de arquivos em nuvem do Windows se registram aqui (OneDrive, iCloud, Dropbox, Google Drive...).
        using (var roots = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager"))
            foreach (var root in roots?.GetSubKeyNames() ?? [])
            {
                using var users = roots!.OpenSubKey(root + @"\UserSyncRoots");
                foreach (var value in users?.GetValueNames() ?? [])
                    if (users!.GetValue(value) is string folder) yield return folder;
            }

        foreach (var name in new[] { "Dropbox", "iCloudDrive", "Google Drive", "Creative Cloud Files" }) yield return Path.Combine(profile, name);
    }
}
