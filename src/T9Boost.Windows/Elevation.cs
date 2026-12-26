using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;

namespace T9Boost.Windows;

/// <summary>Única lista de operações que o processo administrativo aceita. Não existe operação que receba caminho ou comando.</summary>
public enum ElevatedOperation
{
    /// <summary>Executa regras do catálogo compilado, identificadas somente por nome.</summary>
    Clean,

    /// <summary>Lê desgaste, temperatura e horas de uso das unidades. Não altera nada.</summary>
    DriveHealth,

    /// <summary>Lê temperatura e consumo do processador até o canal ser fechado. Não altera nada.</summary>
    CpuSensors,

    /// <summary>
    /// Instala o driver fixado em <see cref="Core.Performance.CpuDriver"/>, se ele faltar, e segue com a leitura acima.
    /// Com <see cref="ElevatedProtocol.Automatic"/>, também cria a tarefa que dispensa o aviso nas próximas leituras.
    /// </summary>
    CpuDriverInstall,

    /// <summary>Remove o driver, somente se foi o T9Boost que o instalou.</summary>
    CpuDriverRemove,

    /// <summary>Remove a tarefa que dispensa o aviso. A leitura volta a pedir autorização.</summary>
    CpuTaskRemove,

    /// <summary>
    /// Inclui o usuário do T9Boost no grupo do Windows que pode medir FPS, o que vale a partir da próxima entrada, e mede enquanto isso.
    /// Pelo canal recebe apenas o número do processo a medir. Desfeito pela operação seguinte.
    /// </summary>
    MeasureFrames,
    RevokeFrameCapture,

    /// <summary>
    /// Cria ou atualiza os módulos do Windows Glass no Windhawk que o usuário já tinha instalado. Recebe somente nível, tema e componentes,
    /// todos de listas fechadas; endereços, versões e hashes são os compilados.
    /// </summary>
    GlassApply,

    /// <summary>Retira apenas os módulos que a operação anterior criou.</summary>
    GlassRemove,

    /// <summary>Cria um ponto de restauração do Windows.</summary>
    RestorePoint,

    /// <summary>
    /// Controla as ventoinhas da placa-mãe até o canal ser fechado e então devolve tudo à BIOS. Pelo canal recebe perfis, conferidos por
    /// <see cref="Core.Fans.FanCommand.IsValid"/>. Sempre com o aviso do Windows.
    /// </summary>
    FanControl,
}

public sealed record ElevatedRequest(ElevatedOperation Operation, IReadOnlyList<string> Rules, bool Simulate, string Pipe);

public sealed record DriveHealth(string Name, string? Serial, int? WearPercent, int? TemperatureCelsius, long? PowerOnHours);

public sealed record ElevatedMessage
{
    public string? Progress { get; init; }
    public RuleResult? Rule { get; init; }
    public IReadOnlyList<DriveHealth>? Drives { get; init; }
    public Core.Performance.CpuReading? Cpu { get; init; }
    public FrameBatch? Frames { get; init; }
    public Core.Fans.CoolingStatus? Cooling { get; init; }
    public RestorePointResult? RestorePoint { get; init; }
    /// <summary>Uma parte opcional não foi possível, com o motivo pronto para o usuário.</summary>
    public string? Notice { get; init; }
    public string? Error { get; init; }
    public bool Finished { get; init; }
}

/// <param name="Run">Número da medição pedida; zero avisa que o processo administrativo está pronto.</param>
/// <param name="Ended">O jogo fechou ou o medidor parou.</param>
public sealed record FrameBatch(int Run, IReadOnlyList<Core.Performance.PresentedFrame> Items, bool Ended = false);

[JsonSerializable(typeof(ElevatedMessage))]
[JsonSerializable(typeof(Core.Fans.FanCommand))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)] // São centenas de quadros por segundo pelo canal.
public sealed partial class ElevatedJson : JsonSerializerContext;

public static partial class ElevatedProtocol
{
    public const string ExecutableName = "T9Boost.Elevado.exe";
    public const string Automatic = "automatico";

    public static string Format(ElevatedRequest r) =>
        $"--operacao {r.Operation} --regras {(r.Rules.Count == 0 ? "-" : string.Join(',', r.Rules))} --simular {r.Simulate} --canal {r.Pipe}";

    /// <summary>Aceita somente o formato exato acima, com valores das listas fechadas de cada operação.</summary>
    public static ElevatedRequest? Parse(string[] args)
    {
        if (args is not ["--operacao", var operationText, "--regras", var rulesText, "--simular", var simulateText, "--canal", var pipe]) return null;
        if (!Enum.GetNames<ElevatedOperation>().Contains(operationText) || !bool.TryParse(simulateText, out var simulate) || !PipeName().IsMatch(pipe)) return null;
        var operation = Enum.Parse<ElevatedOperation>(operationText);
        string[] rules = rulesText == "-" ? [] : rulesText.Split(',');
        var accepted = operation switch
        {
            ElevatedOperation.Clean => rules.Length > 0 && rules.All(r => CleaningCatalog.Find(r) is { RequiresElevation: true }),
            ElevatedOperation.GlassApply => !simulate && Core.Glass.GlassPlan.FromTokens(rules) is not null,
            ElevatedOperation.CpuDriverInstall => !simulate && rules is [] or [Automatic],
            ElevatedOperation.CpuDriverRemove or ElevatedOperation.CpuTaskRemove => !simulate && rules.Length == 0,
            _ => rules.Length == 0,
        };
        if (!accepted) return null;
        return new(operation, rules, simulate, pipe);
    }

    [GeneratedRegex(@"\AT9Boost-[0-9a-f]{32}\z")]
    private static partial Regex PipeName();
}

public sealed class ElevationDeclinedException() : Exception("A autorização de administrador não foi concedida.");

internal sealed class Ending(Action? action) : IDisposable
{
    public void Dispose() => action?.Invoke();
}

/// <summary>
/// Inicia o processo administrativo sob demanda, com o aviso do Controle de Conta de Usuário, e recebe os resultados por um canal local.
/// O processo existe apenas durante a operação; o aplicativo principal nunca é executado como administrador.
/// </summary>
public sealed class ElevatedRunner(string directory)
{
    public string ExecutablePath => Path.Combine(directory, ElevatedProtocol.ExecutableName);

    public static bool IsAdministrator
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <param name="received">Usado em leituras contínuas: recebe cada mensagem na hora, em vez de acumulá-la.</param>
    /// <param name="withoutPrompt">Aciona <see cref="SensorTask"/> em vez de pedir autorização. Só existe para a leitura do processador.</param>
    /// <param name="connected">Usado quando a operação recebe pedidos: entrega o lado de escrita do canal.</param>
    public async Task<IReadOnlyList<ElevatedMessage>> RunAsync(ElevatedOperation operation, IReadOnlyList<string> rules, bool simulate, IProgress<string>? progress, CancellationToken cancellation, Action<ElevatedMessage>? received = null, Action<StreamWriter>? connected = null, bool withoutPrompt = false)
    {
        var pipeName = "T9Boost-" + Guid.NewGuid().ToString("N");
        // CurrentUserOnly recusaria o caso de um administrador diferente aprovar a elevação; a identidade é conferida pelo processo.
        await using var pipe = new NamedPipeServerStream(pipeName, connected is null ? PipeDirection.In : PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);
        if (withoutPrompt)
        {
            if (operation != ElevatedOperation.CpuSensors) throw new ArgumentException("Esta operação sempre pede autorização.", nameof(withoutPrompt));
            SensorTask.Run(pipeName);
            return await ReceiveAsync(pipe, ProcessPathMatches, WaitForExit, progress, cancellation, received, connected).ConfigureAwait(false);
        }

        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(ExecutablePath, ElevatedProtocol.Format(new(operation, rules, simulate, pipeName)))
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = directory,
            }) ?? throw new InvalidOperationException("O processo administrativo não iniciou.");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new ElevationDeclinedException();
        }

        using (process)
            return await ReceiveAsync(pipe, client => client == process.Id, _ => process.WaitForExit(6000), progress, cancellation, received, connected).ConfigureAwait(false);
    }

    /// <summary>Pela tarefa, quem abre o processo é o Windows: o que prova a identidade é o executável, que só administradores podem trocar.</summary>
    private bool ProcessPathMatches(uint client) => Core.Files.PathGuard.Comparer.Equals(ProcessProbe.PathOf(client), ExecutablePath);

    private static void WaitForExit(uint client)
    {
        for (var i = 0; i < 60 && ProcessProbe.PathOf(client) is not null; i++) Thread.Sleep(100);
    }

    private static async Task<IReadOnlyList<ElevatedMessage>> ReceiveAsync(NamedPipeServerStream pipe, Func<uint, bool> isOurs, Action<uint> waitForExit, IProgress<string>? progress, CancellationToken cancellation, Action<ElevatedMessage>? received, Action<StreamWriter>? connected)
    {
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        connect.CancelAfter(TimeSpan.FromSeconds(30));
        await pipe.WaitForConnectionAsync(connect.Token).ConfigureAwait(false);
        if (!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || !isOurs(client))
            throw new InvalidOperationException("Um processo desconhecido tentou se conectar ao canal administrativo.");

        connected?.Invoke(new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true });
        var messages = new List<ElevatedMessage>();
        using var reader = new StreamReader(pipe);
        // Uma leitura contínua termina quando o canal fecha. Espera o processo sair, para não prender o executável durante uma atualização.
        using var ending = new Ending(received is null ? null : () =>
        {
            pipe.Dispose();
            waitForExit(client);
        });
        while (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) is { } line)
        {
            var message = JsonSerializer.Deserialize(line, ElevatedJson.Default.ElevatedMessage)!;
            if (message.Progress is not null) progress?.Report(message.Progress);
            else if (received is not null) received(message);
            else messages.Add(message);
            if (message.Finished) return messages;
        }

        LocalLog.Error("O processo administrativo terminou sem confirmar a conclusão.");
        messages.Add(new() { Error = "O processo administrativo foi interrompido antes de terminar." });
        return messages;
    }
}
