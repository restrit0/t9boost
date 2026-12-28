using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Games;
using T9Boost.Core.StartMenu;

namespace T9Boost.Windows.StartMenu;

public enum PowerChoice
{
    Lock,
    Sleep,
    Restart,
    ShutDown,
    SignOut,
}

/// <summary>O que os menus do T9Boost abrem: aplicativos da lista do Windows, jogos pela própria loja, pastas do usuário e as opções de energia.</summary>
public static partial class StartActions
{
    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Abre pelo identificador, como o menu original: o próprio Windows decide como iniciar cada tipo de aplicativo.</summary>
    /// <remarks>Um atalho que ficou em uma versão apagada abre a mais nova do mesmo programa.</remarks>
    public static bool Open(StartApp app) =>
        AppProgram.IsLost(app) && AppProgram.Newer(app.Target!) is { } newer ? Start(new(newer) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(newer) })
            : Start(new($@"shell:AppsFolder\{app.Id}") { UseShellExecute = true, WorkingDirectory = Profile });

    /// <summary>O Windows pergunta antes. Só para aplicativos que são um executável.</summary>
    public static bool OpenAsAdministrator(StartApp app) => CanElevate(app) && Start(new(app.Target!) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(app.Target) });

    public static bool CanElevate(StartApp app) => app.Target is { } target && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target);

    public static bool Open(InstalledGame game) => StartGames.AddressOf(game) is { } address && Start(new(address) { UseShellExecute = true });

    public static bool OpenSettings(string address) => StartCatalog.Pages.Any(p => p.Address == address) && Shell.OpenTool(address);

    /// <summary>Pesquisa de arquivos do Explorador, na pasta do usuário.</summary>
    public static bool FindFiles(string text) => Start(new($"search-ms:query={Uri.EscapeDataString(text)}&crumb=location:{Uri.EscapeDataString(Profile)}") { UseShellExecute = true });

    /// <summary>Documentos, Imagens ou Downloads, onde quer que o usuário os tenha colocado.</summary>
    public static bool OpenFolder(string name)
    {
        var folder = name switch
        {
            "Documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "Downloads" => WindowsLocations.KnownFolder(new("374DE290-123F-4565-9164-39C4925E467B")) ?? Path.Combine(Profile, "Downloads"), _ => "",
        };
        return folder.Length > 0 && Shell.OpenFile(folder);
    }

    public static bool Do(PowerChoice choice) => choice switch
    {
        PowerChoice.Lock => LockWorkStation() != 0,
        PowerChoice.Sleep => SetSuspendState(0, 0, 0) != 0,
        _ => Start(new(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), Arguments(choice, StartsFast)) { UseShellExecute = false, CreateNoWindow = true }),
    };

    /// <summary>Sem "/f": um programa com trabalho não salvo ainda pode perguntar antes de fechar, como no menu original.</summary>
    internal static string Arguments(PowerChoice choice, bool startsFast) => choice switch { PowerChoice.Restart => "/r /t 0", PowerChoice.SignOut => "/l", _ => startsFast ? "/s /hybrid /t 0" : "/s /t 0" };

    /// <summary>"Inicialização rápida" ligada: desligar guarda o sistema como o botão original faz.</summary>
    private static bool StartsFast
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            return key?.GetValue("HiberbootEnabled") is 1;
        }
    }

    /// <summary>Primeiro nome de quem está usando o computador, como aparece na conta do Windows.</summary>
    public static unsafe string UserName()
    {
        var name = Environment.UserName;
        byte* data = null;
        try
        {
            if (NetUserGetInfo(null, name, 10, &data) == 0 && data is not null && Marshal.PtrToStringUni(((nint*)data)[3]) is { } full && full.Trim().Length > 0) name = full.Trim();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Fica o nome da conta.
        }
        finally
        {
            if (data is not null) _ = NetApiBufferFree(data);
        }

        return name.Split(' ')[0];
    }

    /// <summary>A foto que a pessoa escolheu para a conta do Windows. Nulo quando ela não escolheu nenhuma. Só é lida para aparecer no menu.</summary>
    public static string? UserPicture()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{identity.User}");
            var folder = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public", "AccountPictures");
            return new[] { "Image240", "Image208", "Image192", "Image448", "Image96" }.Select(size => key?.GetValue(size) as string)
                .FirstOrDefault(file => file is not null && Path.IsPathFullyQualified(file) && Core.Files.PathGuard.IsInside(file, folder) && File.Exists(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }

    private static bool Start(ProcessStartInfo info)
    {
        try
        {
            using var process = Process.Start(info);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or COMException or InvalidOperationException)
        {
            LocalLog.Warn($"Menu Iniciar: não foi possível abrir {info.FileName}: {e.Message}");
            return e is Win32Exception { NativeErrorCode: 1223 }; // Cancelado pelo usuário na pergunta do Windows: não é falha.
        }
    }

    [LibraryImport("user32.dll")]
    private static partial int LockWorkStation();

    [LibraryImport("powrprof.dll")]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte noWake);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int NetUserGetInfo(string? server, string user, int level, byte** data);

    [LibraryImport("netapi32.dll")]
    private static unsafe partial int NetApiBufferFree(void* data);
}
