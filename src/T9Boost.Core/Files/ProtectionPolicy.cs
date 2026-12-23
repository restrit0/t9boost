using System.Collections.Frozen;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace T9Boost.Core.Files;

public enum ProtectionReason
{
    None,
    System,
    Application,
    Game,
    Project,
    CreativeProject,
    Credential,
    Database,
    Configuration,
    Fiscal,
    Backup,
    Cloud,
    Encrypted,
    Link,
    UserProtected,
    UserIgnored,
    Quarantine,
    Unverifiable,
}

public readonly record struct ProtectionVerdict(ProtectionReason Reason, string Detail)
{
    public static readonly ProtectionVerdict None = new(ProtectionReason.None, "");
    public bool IsProtected => Reason != ProtectionReason.None;
}

public enum ExclusionKind
{
    Protect,
    Ignore,
}

public sealed record UserExclusion(string Path, ExclusionKind Kind);

/// <summary>
/// Decide o que o T9Boost nunca pode tocar. Na dúvida o resultado é "protegido".
/// A política é avaliada durante a análise e novamente, a partir do disco, imediatamente antes de cada operação.
/// </summary>
public sealed class ProtectionPolicy
{
    public const string QuarantineMarker = ".t9quarentena";

    // FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: arquivos "somente na nuvem".
    private const FileAttributes CloudRecall = (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private static readonly FrozenSet<string> SystemDirectoryNames = Set(
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "System Volume Information", "$Recycle.Bin",
        "$RECYCLE.BIN", "Recovery", "$WinREAgent", "$Windows.~BT", "$Windows.~WS", "$SysReset", "PerfLogs", "MSOCache", "WindowsApps", "WpSystem",
        "Boot", "EFI", "Config.Msi", "AppData", "WUDownloadCache", "DeliveryOptimization");

    private static readonly FrozenSet<string> GameDirectoryNames = Set(
        "steamapps", "SteamLibrary", "Steam", "Epic Games", "Riot Games", "Battle.net", "XboxGames", "GOG Games", "EA Games",
        "Ubisoft Game Launcher", "Rockstar Games");

    private static readonly FrozenSet<string> CloudDirectoryNames = Set(
        "Dropbox", "Google Drive", "GoogleDrive", "My Drive", "Meu Drive", "iCloudDrive", "iCloud Drive", "iCloud Photos", "iCloudPhotos",
        "Creative Cloud Files", "MEGA", "MEGAsync", "pCloud Drive", "Box", "Nextcloud", "Syncthing");

    private static readonly FrozenSet<string> StrongProjectMarkers = Set(".git", ".hg", ".svn", ".bzr", ".jj");

    private static readonly FrozenSet<string> ProjectMarkers = Set(
        ".idea", ".vs", ".vscode", ".claude", "CLAUDE.md", "node_modules", "package.json", "pnpm-workspace.yaml", "tsconfig.json", "deno.json",
        "pyproject.toml", "requirements.txt", "setup.py", "Pipfile", "venv", ".venv", "conda-meta", "Cargo.toml", "go.mod", "pom.xml",
        "build.gradle", "build.gradle.kts", "settings.gradle", "composer.json", "Gemfile", "CMakeLists.txt", "Makefile", "Dockerfile",
        "docker-compose.yml", "compose.yaml", "global.json", "nuget.config", "pubspec.yaml", "ProjectSettings", "project.godot", "wp-config.php");

    private static readonly FrozenSet<string> ProjectExtensions = Set(".sln", ".slnx", ".csproj", ".vbproj", ".fsproj", ".vcxproj", ".xcodeproj",
        ".uproject", ".code-workspace");

    // Arquivos-mestre de edição: a mídia ao redor costuma estar vinculada a eles.
    private static readonly FrozenSet<string> CreativeMasterExtensions = Set(".prproj", ".aep", ".aepx", ".indd", ".drp", ".veg", ".blend",
        ".c4d", ".max", ".ma", ".mb", ".flp", ".als", ".ptx", ".cpr", ".kdenlive", ".fcpbundle", ".sesx");

    private static readonly FrozenSet<string> CreativeExtensions = Set(".psd", ".psb", ".ai", ".eps", ".idml", ".xd", ".fig", ".sketch", ".afdesign",
        ".afphoto", ".afpub", ".cdr", ".lrcat", ".lrtemplate", ".prin", ".mogrt", ".ase", ".atn", ".abr", ".kra", ".xcf", ".clip", ".procreate", ".skp",
        ".dwg", ".dxf", ".step", ".stp", ".rvt", ".fla");

    private static readonly FrozenSet<string> CredentialExtensions = Set(".pem", ".key", ".pfx", ".p12", ".p7b", ".p8", ".cer", ".crt", ".der", ".jks",
        ".keystore", ".kdbx", ".kdb", ".ppk", ".gpg", ".pgp", ".asc", ".ovpn", ".rdp", ".wallet", ".1pux", ".agilekeychain", ".mobileprovision");

    private static readonly FrozenSet<string> CredentialNames = Set("id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", "known_hosts", "authorized_keys",
        ".netrc", "_netrc", ".npmrc", ".pypirc", ".git-credentials", "credentials", "wallet.dat", "secrets.json", "credentials.json", "token.json");

    private static readonly FrozenSet<string> DatabaseExtensions = Set(".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ndf", ".ldf", ".accdb", ".mdb",
        ".sql", ".dbf", ".fdb", ".gdb", ".frm", ".ibd", ".myd", ".myi", ".realm", ".parquet", ".dump", ".db-wal", ".db-shm");

    private static readonly FrozenSet<string> ConfigurationExtensions = Set(".ini", ".cfg", ".conf", ".config", ".reg", ".json", ".jsonc", ".yaml",
        ".yml", ".toml", ".xml", ".properties", ".plist", ".inf", ".pol", ".admx", ".vcfg");

    private static readonly FrozenSet<string> BackupExtensions = Set(".bak", ".backup", ".bkp", ".vhd", ".vhdx", ".vmdk", ".vdi", ".qcow2", ".ova",
        ".ovf", ".avhdx", ".vmcx", ".pst", ".ost", ".tib", ".tibx", ".mrimg", ".vbk", ".vib", ".gho", ".wim", ".esd", ".wbcat", ".abk", ".asd", ".wbk",
        ".autosave", ".autorecover");

    private static readonly FrozenSet<string> FiscalExtensions = Set(".dec", ".rec", ".dbk", ".ofx", ".qif", ".ret", ".rem");

    private static readonly FrozenSet<string> FiscalWords = Set("nfe", "nfse", "nfce", "danfe", "cte", "irpf", "irpj", "darf", "dasn", "mei",
        "imposto", "impostos", "tributo", "fiscal", "fiscais", "holerite", "contracheque", "rendimentos", "inss", "fgts", "esocial", "sped",
        "boleto", "comprovante", "recibo", "fatura", "contrato", "procuracao", "escritura", "certidao", "cnpj", "cpf", "receita", "invoice", "receipt",
        "tax", "contabil", "contabilidade", "extrato");

    private static readonly FrozenSet<string> BackupWords = Set("backup", "backups", "bkp", "bak", "recovery", "recuperacao", "recuperado");

    private static readonly FrozenSet<string> CredentialWords = Set("senha", "senhas", "password", "passwords", "credencial", "credenciais",
        "mnemonic", "seedphrase", "2fa", "recoverycodes");

    private readonly string[] _critical;
    private readonly string[] _cloud;
    private readonly HashSet<string> _personalRoots;
    private readonly UserExclusion[] _exclusions;
    private readonly string _profile;

    public ProtectionPolicy(SystemLocations locations, IEnumerable<UserExclusion>? exclusions = null)
    {
        Locations = locations;
        _critical = locations.CriticalDirectories
            .Append(locations.WindowsDirectory).Append(locations.ProgramData)
            .Append(locations.LocalAppData).Append(locations.RoamingAppData)
            .Where(p => p.Length > 0).Distinct(PathGuard.Comparer).ToArray();
        _cloud = [.. locations.CloudDirectories.Where(p => p.Length > 0)];
        _profile = locations.UserProfile;
        _personalRoots = new HashSet<string>(locations.PersonalFolders.Select(f => f.Path), PathGuard.Comparer) { locations.UserProfile };
        _exclusions = exclusions?.ToArray() ?? [];
    }

    public SystemLocations Locations { get; }

    /// <summary>
    /// Nas raízes pessoais (Downloads, Área de Trabalho...) e na raiz de um disco, um arquivo solto como "package.json"
    /// não transforma tudo ao redor em projeto. Nessas pastas somente marcadores inequívocos, como .git, são considerados.
    /// </summary>
    public bool IsPersonalRoot(string directory) => _personalRoots.Contains(directory) || Path.GetPathRoot(directory) == directory;

    /// <summary>Avalia uma pasta pelo nome e pela localização. Uma pasta protegida protege todo o seu conteúdo.</summary>
    public ProtectionVerdict CheckDirectoryLocation(string directory)
    {
        foreach (var exclusion in _exclusions)
        {
            if (!PathGuard.IsInside(directory, exclusion.Path)) continue;
            return exclusion.Kind == ExclusionKind.Protect
                ? new(ProtectionReason.UserProtected, "Protegido por você")
                : new(ProtectionReason.UserIgnored, "Ignorado por você");
        }

        foreach (var critical in _critical)
            if (PathGuard.IsInside(directory, critical)) return new(ProtectionReason.System, "Pasta essencial do Windows ou de aplicativos");
        foreach (var cloud in _cloud)
            if (PathGuard.IsInside(directory, cloud)) return new(ProtectionReason.Cloud, "Sincronizado com a nuvem");

        var name = Path.GetFileName(directory);
        if (name.Length == 0) return ProtectionVerdict.None;
        if (SystemDirectoryNames.Contains(name) || name[0] == '$') return new(ProtectionReason.System, "Pasta do sistema");
        if (GameDirectoryNames.Contains(name)) return new(ProtectionReason.Game, "Biblioteca de jogos");
        if (CloudDirectoryNames.Contains(name) || name.StartsWith("OneDrive", PathGuard.Comparison)) return new(ProtectionReason.Cloud, "Sincronizado com a nuvem");
        if (StrongProjectMarkers.Contains(name)) return new(ProtectionReason.Project, "Repositório de código");
        if (name[0] == '.') return new(ProtectionReason.Configuration, "Pasta de configuração");
        if (Words(name).Any(BackupWords.Contains)) return new(ProtectionReason.Backup, "Pasta de backup");
        if (Words(name).Any(FiscalWords.Contains)) return new(ProtectionReason.Fiscal, "Pasta de documentos fiscais ou contratos");

        return ProtectionVerdict.None;
    }

    /// <summary>Avalia uma pasta pelo que existe dentro dela: repositórios, projetos, aplicativos portáteis e quarentena.</summary>
    public ProtectionVerdict CheckDirectoryContents(string directory, IEnumerable<string> entryNames)
    {
        var personalRoot = IsPersonalRoot(directory);
        var hasExecutable = false;
        var hasLibrary = false;
        foreach (var name in entryNames)
        {
            if (name.Equals(QuarantineMarker, PathGuard.Comparison)) return new(ProtectionReason.Quarantine, "Quarentena do T9Boost");
            if (StrongProjectMarkers.Contains(name)) return new(ProtectionReason.Project, "Repositório de código");
            if (personalRoot) continue;

            var extension = Path.GetExtension(name);
            if (ProjectMarkers.Contains(name) || ProjectExtensions.Contains(extension)) return new(ProtectionReason.Project, "Projeto de desenvolvimento");
            if (CreativeMasterExtensions.Contains(extension)) return new(ProtectionReason.CreativeProject, "Projeto de edição ou criação");
            if (name.StartsWith("unins0", PathGuard.Comparison)) return new(ProtectionReason.Application, "Aplicativo instalado");
            hasExecutable |= extension.Equals(".exe", PathGuard.Comparison);
            hasLibrary |= extension.Equals(".dll", PathGuard.Comparison);
        }

        return hasExecutable && hasLibrary ? new(ProtectionReason.Application, "Aplicativo portátil ou instalado") : ProtectionVerdict.None;
    }

    /// <summary>Avalia um arquivo isoladamente, por atributos, nome e extensão.</summary>
    public ProtectionVerdict CheckFile(string path, FileAttributes attributes)
    {
        if ((attributes & CloudRecall) != 0 || (attributes & FileAttributes.Offline) != 0) return new(ProtectionReason.Cloud, "Disponível somente na nuvem");
        if ((attributes & FileAttributes.ReparsePoint) != 0) return new(ProtectionReason.Link, "Link simbólico ou ponto de montagem");
        if ((attributes & FileAttributes.System) != 0) return new(ProtectionReason.System, "Arquivo de sistema");
        if ((attributes & FileAttributes.Encrypted) != 0) return new(ProtectionReason.Encrypted, "Criptografado pelo Windows (EFS)");

        foreach (var exclusion in _exclusions)
            if (exclusion.Path.Equals(path, PathGuard.Comparison))
                return exclusion.Kind == ExclusionKind.Protect
                    ? new(ProtectionReason.UserProtected, "Protegido por você")
                    : new(ProtectionReason.UserIgnored, "Ignorado por você");

        var name = Path.GetFileName(path);
        var extension = Path.GetExtension(name);

        if (name.StartsWith(".env", PathGuard.Comparison) || CredentialNames.Contains(name) || CredentialExtensions.Contains(extension))
            return new(ProtectionReason.Credential, "Credencial, chave ou certificado");
        if (DatabaseExtensions.Contains(extension)) return new(ProtectionReason.Database, "Banco de dados");
        if (CreativeExtensions.Contains(extension) || CreativeMasterExtensions.Contains(extension)) return new(ProtectionReason.CreativeProject, "Arquivo de projeto de criação");
        if (ProjectExtensions.Contains(extension) || StrongProjectMarkers.Contains(name)) return new(ProtectionReason.Project, "Projeto de desenvolvimento");
        if (BackupExtensions.Contains(extension)) return new(ProtectionReason.Backup, "Backup, disco virtual ou recuperação");
        if (FiscalExtensions.Contains(extension)) return new(ProtectionReason.Fiscal, "Documento fiscal ou bancário");
        if (ConfigurationExtensions.Contains(extension) || name[0] == '.') return new(ProtectionReason.Configuration, "Arquivo de configuração ou dados estruturados");

        foreach (var word in Words(Path.GetFileNameWithoutExtension(name)))
        {
            if (FiscalWords.Contains(word)) return new(ProtectionReason.Fiscal, "Nome sugere documento fiscal, comprovante ou contrato");
            if (CredentialWords.Contains(word)) return new(ProtectionReason.Credential, "Nome sugere senha ou credencial");
            if (BackupWords.Contains(word)) return new(ProtectionReason.Backup, "Nome sugere backup ou recuperação");
        }

        return ProtectionVerdict.None;
    }

    /// <summary>Inicia uma revalidação completa a partir do disco. O cache de pastas vale apenas para um lote de operações.</summary>
    public RevalidationSession BeginRevalidation() => new(this);

    /// <summary>Divide um nome em palavras sem acentos: "NF-e_Março2024" → nf, e, nfe, marco, 2024.</summary>
    internal static IEnumerable<string> Words(string name)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        var kind = 0;
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var nextKind = char.IsLetter(c) ? 1 : char.IsDigit(c) ? 2 : 0;
            if (nextKind != kind && current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }

            if (nextKind != 0) current.Append(char.ToLowerInvariant(c));
            kind = nextKind;
        }

        if (current.Length > 0) words.Add(current.ToString());
        for (var i = 0; i < words.Count; i++)
        {
            yield return words[i];
            // Junta pares curtos para reconhecer "NF-e", "CT-e" e "NFS-e".
            if (i + 1 < words.Count && words[i + 1].Length == 1) yield return words[i] + words[i + 1];
        }
    }

    private static FrozenSet<string> Set(params string[] values) => values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public sealed class RevalidationSession(ProtectionPolicy policy)
    {
        private readonly ConcurrentDictionary<string, ProtectionVerdict> _directories = new(PathGuard.Comparer);

        public ProtectionVerdict Check(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Directory) == 0)
                {
                    var file = policy.CheckFile(path, attributes);
                    if (file.IsProtected) return file;
                }
                else
                {
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return new(ProtectionReason.Link, "Link simbólico ou ponto de montagem");
                    var self = CheckDirectory(path);
                    if (self.IsProtected) return self;
                }

                foreach (var directory in PathGuard.Ancestors(path))
                {
                    var verdict = CheckDirectory(directory);
                    if (verdict.IsProtected) return verdict;
                }

                return ProtectionVerdict.None;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new(ProtectionReason.Unverifiable, "Não foi possível verificar a proteção");
            }
        }

        private ProtectionVerdict CheckDirectory(string directory)
        {
            if (_directories.TryGetValue(directory, out var cached)) return cached;
            var verdict = policy.CheckDirectoryLocation(directory);
            if (!verdict.IsProtected)
            {
                if (Path.GetPathRoot(directory) != directory && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    verdict = new(ProtectionReason.Link, "Dentro de um link ou ponto de montagem");
                else if (!PathGuard.IsStrictlyInside(policy._profile, directory)) // "C:\Users" não pertence ao usuário e não precisa ser lida.
                    verdict = policy.CheckDirectoryContents(directory, Directory.EnumerateFileSystemEntries(directory).Select(p => Path.GetFileName(p)));
            }

            return _directories.GetOrAdd(directory, verdict);
        }
    }
}
