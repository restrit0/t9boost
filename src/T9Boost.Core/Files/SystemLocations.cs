namespace T9Boost.Core.Files;

public sealed record PersonalFolder(string Name, string Path);

/// <summary>Pastas conhecidas do computador. No Windows são descobertas pelas APIs oficiais; nos testes, injetadas.</summary>
public sealed record SystemLocations
{
    public required string WindowsDirectory { get; init; }
    public required string UserProfile { get; init; }
    public required string LocalAppData { get; init; }
    public required string RoamingAppData { get; init; }
    public required string ProgramData { get; init; }
    public required string TempDirectory { get; init; }

    /// <summary>Diretórios que nunca podem ser analisados como arquivos pessoais nem alterados.</summary>
    public IReadOnlyList<string> CriticalDirectories { get; init; } = [];

    /// <summary>Raízes de serviços de sincronização em nuvem (OneDrive, iCloud, Dropbox...).</summary>
    public IReadOnlyList<string> CloudDirectories { get; init; } = [];

    public IReadOnlyList<PersonalFolder> PersonalFolders { get; init; } = [];
}
