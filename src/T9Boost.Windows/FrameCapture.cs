using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;

namespace T9Boost.Windows;

public enum CaptureAccess
{
    /// <summary>O PresentMon não está na pasta do aplicativo (compilação de desenvolvimento).</summary>
    Missing,

    /// <summary>Falta autorizar uma vez.</summary>
    NotAllowed,

    /// <summary>Autorizado, mas o Windows só aplica a permissão na próxima entrada do usuário.</summary>
    NeedsSignIn,
    Allowed,
}

/// <summary>Quem mede os quadros: o próprio T9Boost, com a permissão do Windows, ou o processo administrativo.</summary>
public interface IFrameSource
{
    Task RunAsync(int processId, FrameDetail detail, Action<PresentedFrame> frame, CancellationToken cancellation);
}

/// <summary>
/// Mede quadros com o PresentMon, que lê eventos do próprio Windows (ETW). Nada é injetado ou aberto no processo do jogo.
/// O Windows exige que o usuário pertença ao grupo "Usuários de Log de Desempenho"; a permissão é concedida uma vez e pode ser desfeita.
/// </summary>
public sealed class FrameCapture(string directory) : IFrameSource
{
    public const string ExecutableName = "PresentMon.exe";
    private const string SessionName = "T9Boost-FPS", DesktopSessionName = "T9Boost-Desktop";
    private const int AccessDenied = 6;

    public string ExecutablePath => Path.Combine(directory, ExecutableName);

    private (CaptureAccess Value, long Stamp)? _access;
    private volatile bool _denied;

    /// <summary>Consultado a cada leitura do painel; o resultado vale por alguns segundos.</summary>
    public CaptureAccess Access
    {
        get
        {
            if (_access is { } known && Stopwatch.GetElapsedTime(known.Stamp) < TimeSpan.FromSeconds(20)) return known.Value;
            var value = Check();
            _access = (value, Stopwatch.GetTimestamp());
            return value;
        }
    }

    /// <summary>A permissão acabou de mudar: consulta o Windows de novo.</summary>
    public void Refresh() => _access = null;

    private CaptureAccess Check()
    {
        if (!File.Exists(ExecutablePath)) return CaptureAccess.Missing;
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        if (!_denied && (principal.IsInRole(WindowsBuiltInRole.Administrator) || principal.IsInRole(PerformanceLogGroup.Sid))) return CaptureAccess.Allowed;
        return PerformanceLogGroup.Contains(identity.User!) ? CaptureAccess.NeedsSignIn : CaptureAccess.NotAllowed;
    }

    /// <summary>
    /// Entrega cada quadro do processo até que ele termine ou a captura seja cancelada. No dia a dia só o intervalo entre quadros interessa:
    /// sem acompanhar GPU, entrada e tela, o Windows gera muito menos eventos. Já Vulkan e OpenGL só aparecem com a tela acompanhada.
    /// Durante um benchmark, a placa de vídeo e o caminho até a tela também são medidos.
    /// </summary>
    public async Task RunAsync(int processId, FrameDetail detail, Action<PresentedFrame> frame, CancellationToken cancellation)
    {
        var session = detail is FrameDetail.Desktop or FrameDetail.DesktopFull ? DesktopSessionName : SessionName;
        // O fim do compositor não pode ser observado sem administrador: quem mede o desktop confere por conta própria.
        using var process = session == DesktopSessionName
            ? Start($"--process_id {processId} --output_stdout --no_console_stats --v1_metrics --no_track_input --no_track_gpu {(detail == FrameDetail.Desktop ? "--no_track_display " : "")}--stop_existing_session --session_name {DesktopSessionName}")
            : Start($"--process_id {processId} --output_stdout --no_console_stats --v1_metrics --no_track_input {(detail == FrameDetail.Benchmark ? "" : "--no_track_gpu ")}{(detail == FrameDetail.Light ? "--no_track_display " : "")}--terminate_on_proc_exit --stop_existing_session --session_name {SessionName}");
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            var reader = new PresentCsvReader();
            while (await process.StandardOutput.ReadLineAsync(cancellation).ConfigureAwait(false) is { } line)
                if (reader.Read(line) is { } presented && presented.ProcessId == processId) frame(presented);
            await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
            if (process.ExitCode == AccessDenied)
            {
                // O Windows recusou apesar do grupo: o aplicativo volta a oferecer o caminho administrativo.
                _denied = true;
                Refresh();
            }

            if (process.ExitCode != 0) LocalLog.Warn($"PresentMon terminou com o código {process.ExitCode}: {(await errors.ConfigureAwait(false)).Trim()}");
        }
        finally
        {
            if (!process.HasExited) await StopAsync(process, session).ConfigureAwait(false);
        }
    }

    /// <summary>Pede ao PresentMon que feche a sessão. Encerrar o processo à força deixaria a sessão de eventos aberta no Windows.</summary>
    private async Task StopAsync(Process process, string session)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            // Esvazia o canal: com ele cheio, o PresentMon não conseguiria terminar.
            var ended = Task.WhenAll(process.StandardOutput.ReadToEndAsync(limit.Token), process.WaitForExitAsync(limit.Token));
            while (!ended.IsCompleted)
            {
                // Repetido porque um medidor recém-aberto pode ainda não ter criado a sessão quando o primeiro pedido chega.
                using var stop = Start($"--terminate_existing_session --session_name {session}");
                _ = stop.StandardOutput.ReadToEndAsync(CancellationToken.None);
                await stop.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await Task.WhenAny(ended, Task.Delay(700, limit.Token)).ConfigureAwait(false);
            }

            await ended.ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or Win32Exception or IOException or InvalidOperationException)
        {
            LocalLog.Warn($"PresentMon não respondeu ao pedido de encerramento: {e.Message}");
            try
            {
                process.Kill();
                process.WaitForExit(2000);
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                // Terminou nesse intervalo.
            }
        }
    }

    private Process Start(string arguments) => Process.Start(new ProcessStartInfo(ExecutablePath, arguments)
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = directory,
    }) ?? throw new InvalidOperationException("O PresentMon não iniciou.");
}

/// <summary>Grupo interno do Windows que permite ler eventos de desempenho. O nome muda com o idioma; o identificador, não.</summary>
public static unsafe partial class PerformanceLogGroup
{
    public static SecurityIdentifier Sid { get; } = new(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null);

    public static bool Contains(SecurityIdentifier user)
    {
        nint resume = 0;
        if (NetLocalGroupGetMembers(null, Name, 0, out var buffer, uint.MaxValue, out var count, out _, ref resume) != 0) return false;
        try
        {
            var members = new ReadOnlySpan<nint>((void*)buffer, (int)count);
            foreach (var member in members)
                if (new SecurityIdentifier(member) == user) return true;
            return false;
        }
        finally
        {
            _ = NetApiBufferFree(buffer);
        }
    }

    /// <summary>Exige administrador. Incluir quem já está no grupo ou retirar quem não está não é erro.</summary>
    internal static void Set(SecurityIdentifier user, bool member)
    {
        var bytes = new byte[user.BinaryLength];
        user.GetBinaryForm(bytes, 0);
        fixed (byte* sid = bytes)
        {
            var entry = (nint)sid;
            var status = member ? NetLocalGroupAddMembers(null, Name, 0, (nint)(&entry), 1) : NetLocalGroupDelMembers(null, Name, 0, (nint)(&entry), 1);
            if (status is not (0 or 1377 /* não é membro */ or 1378 /* já é membro */)) throw new Win32Exception((int)status);
        }
    }

    private static string Name => ((NTAccount)Sid.Translate(typeof(NTAccount))).Value.Split('\\')[^1];

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupGetMembers(string? server, string group, uint level, out nint buffer, uint length, out uint read, out uint total, ref nint resume);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupAddMembers(string? server, string group, uint level, nint members, uint count);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupDelMembers(string? server, string group, uint level, nint members, uint count);

    [LibraryImport("netapi32.dll")]
    private static partial uint NetApiBufferFree(nint buffer);
}

/// <summary>Concede ou retira a permissão de medir FPS para o usuário que abriu o T9Boost, mesmo que outro administrador tenha aprovado o aviso.</summary>
public static class FrameCapturePermission
{
    public static void Set(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, bool allowed) => PerformanceLogGroup.Set(PipePeer.User(pipe), allowed);
}

internal static class PipePeer
{
    /// <summary>O usuário é descoberto pelo dono do outro lado do canal; ninguém o informa por parâmetro.</summary>
    public static SecurityIdentifier User(Microsoft.Win32.SafeHandles.SafePipeHandle pipe)
    {
        if (!Native.GetNamedPipeServerProcessId(pipe, out var server)) throw new Win32Exception();
        using var process = Native.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, server);
        if (process.IsInvalid || !Native.OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) throw new Win32Exception();
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
            return identity.User ?? throw new InvalidOperationException("O usuário do T9Boost não foi identificado.");
    }
}
