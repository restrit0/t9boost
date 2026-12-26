using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Xml.Linq;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

/// <summary>
/// Tarefa do Agendador do Windows que abre o leitor de temperatura como administrador sem o aviso, a pedido expresso do usuário.
/// Não tem horário nem gatilho: só começa quando o T9Boost pede. Serve somente para a leitura; as demais operações continuam com aviso.
/// </summary>
public static class SensorTask
{
    public const string FolderName = "T9Boost", TaskName = "Temperatura do processador";
    /// <summary>Iniciador nativo que descarta as variáveis de ambiente do usuário e só sabe abrir a leitura.</summary>
    public const string LauncherName = "T9Boost.Leitor.exe";

    // Sem o segundo valor, o Agendador acrescentaria por conta própria uma permissão para o usuário da tarefa.
    private const int CreateOrUpdate = 0x6, DontAddPrincipalAccess = 0x10, InteractiveToken = 3;

    /// <summary>O único dado que quem aciona a tarefa informa é o nome do canal, conferido pelo iniciador e pelo processo administrativo.</summary>
    private const string Arguments = "$(Arg0)";

    /// <summary>Existe, está ligada e abre exatamente o iniciador desta pasta.</summary>
    public static bool IsReady(string directory) => Check(directory) == CpuPermission.Ready;

    /// <summary>Uma falha do Agendador, comum logo depois de ligar o PC, não é confundida com a falta da tarefa: isso traria um aviso à toa.</summary>
    public static CpuPermission Check(string directory)
    {
        var executable = Path.Combine(directory, LauncherName);
        try
        {
            return File.Exists(executable) && Find() is { } task && (bool)task.Enabled && Matches((string)task.Xml, executable) ? CpuPermission.Ready : CpuPermission.Missing;
        }
        catch (Exception e) when (IsExpected(e))
        {
            LocalLog.Warn($"Agendador do Windows: {e.Message}");
            return CpuPermission.Unknown;
        }
    }

    public static bool Exists
    {
        get
        {
            try
            {
                return Find() is not null;
            }
            catch (Exception e) when (IsExpected(e))
            {
                return false;
            }
        }
    }

    public static void Run(string pipe) => (Find() ?? throw new InvalidOperationException("A tarefa do leitor não existe.")).Run(pipe);

    /// <summary>Chamado no processo administrativo, para o usuário que está do outro lado do canal.</summary>
    public static void Create(SecurityIdentifier user, string directory)
    {
        var executable = Path.Combine(directory, LauncherName);
        if (!File.Exists(executable)) throw new InvalidOperationException("Falta uma parte do T9Boost, então a autorização não ficou guardada. Reinstale o T9Boost.");
        using (var identity = WindowsIdentity.GetCurrent())
            if (identity.User != user) throw new InvalidOperationException("A sua conta do Windows não é de administrador, então a autorização não pode ficar guardada.");
        // Um programa comum que pudesse trocar um destes arquivos ganharia administrador.
        if (!IsProtected(directory)) throw new InvalidOperationException("O T9Boost não está na pasta Arquivos de Programas, então a autorização não pode ficar guardada. Reinstale na pasta padrão.");
        // Só administradores alteram a tarefa. O usuário pode vê-la e iniciá-la.
        var access = $"O:BAG:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;{user.Value})";
        var service = Connect();
        dynamic folder;
        try
        {
            folder = service.GetFolder("\\" + FolderName);
        }
        catch (Exception e) when (IsMissing(e))
        {
            folder = service.GetFolder("\\").CreateFolder(FolderName, access);
        }

        folder.RegisterTask(TaskName, Definition(user.Value, executable), CreateOrUpdate | DontAddPrincipalAccess, null, null, InteractiveToken, access);
    }

    /// <summary>Exige administrador. A tarefa que não existe não é erro.</summary>
    public static void Remove()
    {
        var service = Connect();
        try
        {
            var folder = service.GetFolder("\\" + FolderName);
            folder.DeleteTask(TaskName, 0);
            if ((int)folder.GetTasks(1).Count == 0) service.GetFolder("\\").DeleteFolder(FolderName, 0);
        }
        catch (Exception e) when (IsMissing(e))
        {
            // Já não existia.
        }
    }

    internal static string Definition(string user, string executable)
    {
        XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        return new XElement(n + "Task", new XAttribute("version", "1.2"),
            new XElement(n + "RegistrationInfo", new XElement(n + "Author", "T9Boost"),
                new XElement(n + "Description", "Lê a temperatura do processador para o painel do T9Boost, sem alterar nada. Só começa quando o T9Boost pede. Para remover: T9Boost, T9Recovery.")),
            new XElement(n + "Triggers"),
            new XElement(n + "Principals", new XElement(n + "Principal", new XAttribute("id", "Author"),
                new XElement(n + "UserId", user), new XElement(n + "LogonType", "InteractiveToken"), new XElement(n + "RunLevel", "HighestAvailable"))),
            new XElement(n + "Settings", new XElement(n + "MultipleInstancesPolicy", "Parallel"), new XElement(n + "DisallowStartIfOnBatteries", false), new XElement(n + "StopIfGoingOnBatteries", false),
                new XElement(n + "AllowStartOnDemand", true), new XElement(n + "Enabled", true), new XElement(n + "Hidden", false), new XElement(n + "ExecutionTimeLimit", "PT0S"), new XElement(n + "Priority", 7)),
            new XElement(n + "Actions", new XAttribute("Context", "Author"),
                new XElement(n + "Exec", new XElement(n + "Command", executable), new XElement(n + "Arguments", Arguments), new XElement(n + "WorkingDirectory", Path.GetDirectoryName(executable))))).ToString(SaveOptions.DisableFormatting);
    }

    internal static bool Matches(string definition, string executable)
    {
        var actions = XElement.Parse(definition).Elements().FirstOrDefault(e => e.Name.LocalName == "Actions")?.Elements().ToList();
        return actions is [{ Name.LocalName: "Exec" } action] && Value("Arguments") == Arguments && PathGuard.Comparer.Equals(Value("Command"), executable);

        string? Value(string name) => action.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
    }

    /// <summary>
    /// Dentro de Arquivos de Programas, com a pasta, tudo o que há nela e as pastas acima fechados à escrita de quem não é administrador.
    /// </summary>
    internal static bool IsProtected(string directory)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (PathGuard.Comparer.Equals(directory, root) || !PathGuard.IsInside(directory, root)) return false;
        for (var parent = new DirectoryInfo(directory); parent is not null && !PathGuard.Comparer.Equals(parent.FullName, root); parent = parent.Parent)
            if (!IsClosed(parent)) return false;
        return new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false }).All(IsClosed);

        static bool IsClosed(FileSystemInfo entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && OnlyAdministratorsWrite(entry is DirectoryInfo folder ? folder.GetAccessControl() : ((FileInfo)entry).GetAccessControl());
    }

    private static bool OnlyAdministratorsWrite(FileSystemSecurity security)
    {
        const int write = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | 0x50000000; // Escrita e controle total genéricos.
        return IsTrusted((SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier))!)
            && security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .All(r => r.AccessControlType == AccessControlType.Deny || ((int)r.FileSystemRights & write) == 0 || IsTrusted((SecurityIdentifier)r.IdentityReference));

        static bool IsTrusted(SecurityIdentifier id) => id.IsWellKnown(WellKnownSidType.LocalSystemSid) || id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || id.IsWellKnown(WellKnownSidType.CreatorOwnerSid)
            || id.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"; // TrustedInstaller
    }

    private static dynamic Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        service.Connect();
        return service;
    }

    private static dynamic? Find()
    {
        try
        {
            return Connect().GetFolder("\\" + FolderName).GetTask(TaskName);
        }
        catch (Exception e) when (IsMissing(e))
        {
            return null;
        }
    }

    private static bool IsMissing(Exception e) => e is FileNotFoundException or DirectoryNotFoundException || e is COMException { HResult: unchecked((int)0x80070002) or unchecked((int)0x80070003) };

    public static bool IsExpected(Exception e) => e is COMException or UnauthorizedAccessException or IOException or SecurityException or InvalidOperationException or System.Xml.XmlException;
}
