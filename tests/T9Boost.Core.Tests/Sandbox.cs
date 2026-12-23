using T9Boost.Core.Cleaning;
using T9Boost.Core.Files;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

/// <summary>Computador de mentira em uma pasta temporária. Nenhum teste toca em arquivos reais do usuário.</summary>
public sealed class Sandbox : IDisposable
{
    public Sandbox(string? parent = null)
    {
        // No Windows a pasta TEMP fica dentro de AppData, que a política de proteção (corretamente) recusa.
        Root = Directory.CreateDirectory(Path.Combine(parent ?? DefaultParent, "t9t-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        Profile = Dir("Users", "Teste");
        Downloads = Dir("Users", "Teste", "Downloads");
        Desktop = Dir("Users", "Teste", "Desktop");
        Locations = new SystemLocations
        {
            WindowsDirectory = Dir("Windows"),
            UserProfile = Profile,
            LocalAppData = Dir("Users", "Teste", "AppData", "Local"),
            RoamingAppData = Dir("Users", "Teste", "AppData", "Roaming"),
            ProgramData = Dir("ProgramData"),
            TempDirectory = Dir("Users", "Teste", "AppData", "Local", "Temp"),
            CriticalDirectories = [Dir("Program Files")],
            CloudDirectories = [Dir("Users", "Teste", "OneDrive")],
            PersonalFolders = [new("Downloads", Downloads), new("Área de Trabalho", Desktop)],
        };
        Quarantine = Path.Combine(Root, "Disco D", "T9Quarentena");
        Database = new Database(Path.Combine(Dir("dados"), "t9boost.db"));
        Journal = new Journal(Database);
    }

    private static string DefaultParent => Environment.GetEnvironmentVariable("T9BOOST_TEST_ROOT")
        ?? (OperatingSystem.IsWindows() ? Path.GetPathRoot(AppContext.BaseDirectory)! : Path.GetTempPath());

    public string Root { get; }
    public string Profile { get; }
    public string Downloads { get; }
    public string Desktop { get; }
    public string Quarantine { get; }
    public SystemLocations Locations { get; }
    public Database Database { get; }
    public Journal Journal { get; }
    public ProtectionPolicy Policy => new(Locations);
    public CleaningEnvironment CleaningEnvironment => new(Locations.WindowsDirectory, Locations.ProgramData, Locations.LocalAppData, Locations.RoamingAppData, Locations.TempDirectory, Root);

    public static DateTime Old => DateTime.UtcNow.AddMonths(-8);

    public string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine([Root, .. parts])).FullName;

    public static string Write(string path, string content = "conteúdo", DateTime? date = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        Age(path, date ?? Old);
        return path;
    }

    public static void Age(string path, DateTime date)
    {
        File.SetCreationTimeUtc(path, date);
        File.SetLastAccessTimeUtc(path, date);
        File.SetLastWriteTimeUtc(path, date);
    }

    public static OperationItem Item(string path) => Directory.Exists(path)
        ? new(new(path, 0, Directory.GetLastWriteTimeUtc(path), true), "Teste")
        : new(new(path, new FileInfo(path).Length, File.GetLastWriteTimeUtc(path)), "Teste");

    public FileOperationService Operations(IFilePlatform? platform = null, long reserved = 0)
    {
        platform ??= new TestPlatform();
        return new(Journal, new SafeFileMover(platform) { ReservedSpace = reserved }, platform);
    }

    public Task<OperationReport> QuarantineAsync(FileOperationService service, params string[] paths) =>
        service.QuarantineAsync([.. paths.Select(Item)], Policy, [Profile], Quarantine, 30, long.MaxValue, false, null, default);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) file.Attributes = FileAttributes.Normal;
        // Links primeiro e sem recursão: a exclusão recursiva do .NET não aceita junctions criadas pelo mklink.
        RemoveLinks(new DirectoryInfo(Root));
        Directory.Delete(Root, true);

        static void RemoveLinks(DirectoryInfo directory)
        {
            foreach (var child in directory.EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0 }).ToList())
                if (child.LinkTarget is not null) child.Delete();
                else RemoveLinks(child);
        }
    }
}

/// <summary>Permite simular outro volume e disco cheio sem precisar de hardware.</summary>
public sealed class TestPlatform : PortableFilePlatform
{
    public bool SeparateVolumes { get; init; }
    public long? AvailableSpace { get; set; }
    public Action<string>? OnStreamsCopied { get; set; }

    public override bool AreOnSameVolume(string path, string otherPath) => !SeparateVolumes;
    public override long GetAvailableSpace(string path) => AvailableSpace ?? long.MaxValue / 2;
    public override void CopyAlternateStreams(string source, string destination) => OnStreamsCopied?.Invoke(destination);
}
