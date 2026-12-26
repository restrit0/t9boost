using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Windows;
using T9Boost.Windows.Fans;
using T9Boost.Windows.Glass;

namespace T9Boost.Elevated;

/// <summary>
/// Processo administrativo de vida curta. Aceita somente operações enumeradas, sobre regras compiladas no próprio executável.
/// Os caminhos vêm do Windows, nunca de quem o chamou, e o canal serve apenas para devolver resultados.
/// </summary>
internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (args is [FanGuardian.Argument]) return ElevatedRunner.IsAdministrator ? FanGuardian.Run(Console.In) : 5;
        if (ElevatedProtocol.Parse(args) is not { } request) return 87; // ERROR_INVALID_PARAMETER
        if (!ElevatedRunner.IsAdministrator) return 5; // ERROR_ACCESS_DENIED

        // Anonymous impede que o servidor do canal use a identidade administrativa deste processo.
        using var pipe = new NamedPipeClientStream(".", request.Pipe, request.Operation is ElevatedOperation.MeasureFrames or ElevatedOperation.FanControl ? PipeDirection.InOut : PipeDirection.Out, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            pipe.Connect(2_000); // O canal existe antes deste processo. Se já fechou, o pedido foi cancelado, e ficar aberto só prenderia o executável.
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            var gate = new Lock();
            void Send(ElevatedMessage message)
            {
                lock (gate) writer.WriteLine(JsonSerializer.Serialize(message, ElevatedJson.Default.ElevatedMessage));
            }
            try
            {
                switch (request.Operation)
                {
                    case ElevatedOperation.Clean: Clean(request, Send); break;
                    case ElevatedOperation.DriveHealth: Send(new() { Drives = DriveHealthReader.Read() }); break;
                    case ElevatedOperation.CpuSensors: CpuSensors.Stream(reading => Send(new() { Cpu = reading })); break;
                    case ElevatedOperation.CpuDriverInstall: InstallCpuDriver(request, pipe.SafePipeHandle, Send); break;
                    case ElevatedOperation.CpuDriverRemove:
                        SensorTask.Remove(); // Primeiro: sem o driver, a permissão não teria para que existir.
                        CpuDriverInstaller.Remove();
                        break;
                    case ElevatedOperation.CpuTaskRemove: SensorTask.Remove(); break;
                    case ElevatedOperation.MeasureFrames: FrameServer.Run(pipe, Send); break;
                    case ElevatedOperation.FanControl: FanServer.Run(pipe, Send); break;
                    case ElevatedOperation.RevokeFrameCapture: FrameCapturePermission.Set(pipe.SafePipeHandle, allowed: false); break;
                    case ElevatedOperation.GlassApply: ApplyGlass(request, Send); break;
                    case ElevatedOperation.GlassRemove: InstalledGlass.Remove(); break;
                    case ElevatedOperation.RestorePoint: Send(new() { RestorePoint = RestorePoint.Create("T9Boost: antes do Windows Glass") }); break;
                }
            }
            catch (Exception e) when (e is not IOException)
            {
                Send(new() { Error = e.Message });
            }

            Send(new() { Finished = true });
            return 0;
        }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            return 1; // O T9Boost foi fechado ou a operação foi cancelada: para imediatamente.
        }
    }

    private static void Clean(ElevatedRequest request, Action<ElevatedMessage> send)
    {
        var platform = new WindowsFilePlatform();
        var engine = new CleaningEngine(WindowsLocations.CleaningEnvironment(WindowsLocations.Discover(platform)), platform, Shell.IsProcessRunning);
        var progress = new Relay(text => send(new() { Progress = text }));
        foreach (var rule in request.Rules.Select(id => CleaningCatalog.Find(id)!))
        {
            RuleResult result;
            try
            {
                result = rule.Method == CleaningMethod.ComponentStore ? ComponentStore(rule, request.Simulate, progress) : engine.Execute(rule, request.Simulate, PauseGate.AlwaysOpen, default, progress);
            }
            catch (Exception e) when (e is not IOException) // IOException indica canal fechado: encerra o processo.
            {
                result = new(rule.Id, 0, 0, 0, "Falha: " + e.Message, Failed: true);
            }

            send(new() { Rule = result });
        }
    }

    private static void ApplyGlass(ElevatedRequest request, Action<ElevatedMessage> send)
    {
        using var http = new HttpClient();
        InstalledGlass.ApplyAsync(request.Rules, http, new Relay(text => send(new() { Progress = text })), default).GetAwaiter().GetResult();
    }

    private static void InstallCpuDriver(ElevatedRequest request, Microsoft.Win32.SafeHandles.SafePipeHandle pipe, Action<ElevatedMessage> send)
    {
        using (var http = new HttpClient())
            CpuDriverInstaller.InstallAsync(http, new Relay(text => send(new() { Progress = text })), default).GetAwaiter().GetResult();
        var allow = request.Rules.Count > 0;
        CpuSensors.Stream(reading =>
        {
            // Só depois da primeira leitura: não faz sentido manter uma permissão para um processador que não informa a temperatura.
            if (allow && reading is not null)
            {
                allow = false;
                try
                {
                    CpuSensors.AllowWithoutPrompt(pipe);
                }
                catch (Exception e)
                {
                    send(new() { Notice = e is InvalidOperationException ? e.Message : "O Windows não aceitou guardar a autorização." }); // A leitura funciona mesmo assim.
                }
            }

            send(new() { Cpu = reading });
        });
    }

    private static RuleResult ComponentStore(CleaningRule rule, bool simulate, IProgress<string> progress)
    {
        if (simulate) return new(rule.Id, 0, 0, 0);
        progress.Report("DISM: limpando componentes substituídos");
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        var before = drive.AvailableFreeSpace;
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Dism.exe"), "/Online /English /Cleanup-Image /StartComponentCleanup")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory,
        })!;
        while (process.StandardOutput.ReadLine() is { } line)
            if (Percentage().Match(line) is { Success: true } match) progress.Report($"DISM: {match.Value}");
        process.WaitForExit();
        var gained = Math.Max(0, drive.AvailableFreeSpace - before);
        return process.ExitCode is 0 or 3010 ? new(rule.Id, 0, gained, 0) : new(rule.Id, 0, 0, 0, $"O DISM terminou com o código {process.ExitCode}", Failed: true);
    }

    [GeneratedRegex(@"\d{1,3}\.\d%")]
    private static partial Regex Percentage();

    private sealed class Relay(Action<string> action) : IProgress<string>
    {
        public void Report(string value) => action(value);
    }
}
