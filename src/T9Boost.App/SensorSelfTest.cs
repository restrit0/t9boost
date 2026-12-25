using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>
/// Permissão permanente do leitor de temperatura, com o driver e o Agendador de verdade. Cria uma tarefa administrativa: só roda em máquinas
/// descartáveis (CI=true). As etapas "preparar" e "remover" rodam como administrador; "usuario", com a conta sem elevação, como no uso real.
/// </summary>
internal sealed class SensorSelfTest
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly List<string> _passed = [], _problems = [];
    private readonly string _directory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static int Run(string output, string stage)
    {
        if (Environment.GetEnvironmentVariable("CI") != "true" || Environment.GetEnvironmentVariable("T9BOOST_DATA") is not { Length: > 0 }) return 87;
        Directory.CreateDirectory(output);
        LocalLog.Initialize(AppPaths.Default.LogDirectory);
        var test = new SensorSelfTest();
        try
        {
            switch (stage)
            {
                case "preparar": test.Prepare(); break;
                case "usuario": test.UseAsync().GetAwaiter().GetResult(); break;
                case "remover": test.Remove(); break;
                default: return 87;
            }
        }
        catch (Exception e)
        {
            test._problems.Add(e.ToString());
        }

        File.WriteAllText(Path.Combine(output, stage + ".json"), JsonSerializer.Serialize(new { aprovado = test._problems.Count == 0, passou = test._passed, problemas = test._problems }, Indented));
        return test._problems.Count == 0 ? 0 : 1;
    }

    private void Expect(bool condition, string description) => (condition ? _passed : _problems).Add(description);

    private void Prepare()
    {
        using var identity = WindowsIdentity.GetCurrent();
        Expect(!SensorTask.Exists, "nenhuma permissão existe antes de o usuário pedir");
        SensorTask.Create(identity.User!, _directory);
        Expect(SensorTask.IsReady(_directory), "a tarefa criada abre o iniciador desta pasta");
        Expect(!SensorTask.IsReady(Path.GetTempPath()), "a tarefa não vale para outra pasta");
        SensorTask.Create(identity.User!, _directory);
        Expect(SensorTask.IsReady(_directory), "criar de novo não falha");
    }

    private async Task UseAsync()
    {
        Expect(!ElevatedRunner.IsAdministrator, "o teste roda sem administrador");
        using var session = new CpuSensorSession(new ElevatedRunner(_directory));
        Expect(session.StartsWithoutPrompt, "o usuário comum enxerga a tarefa");
        for (var i = 1; i <= 2; i++)
        {
            var state = await session.StartAsync().WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            // Uma máquina virtual esconde o sensor: a explicação só chega pelo canal, vinda do processo administrativo.
            var answered = state == CpuSensorState.Running ? session.Current is { Temperature: > 0 and < 126 } : session.Error == "O driver está ativo, mas este processador não informou a temperatura.";
            Expect(answered && session.StartsWithoutPrompt, $"leitura {i} respondida sem aviso: {state} {session.Current?.Temperature:0} {session.Error}");
            await session.StopAsync().ConfigureAwait(false);
        }

        Expect(await GoneAsync().ConfigureAwait(false), "o processo administrativo termina junto com a leitura");
        var pipe = "T9Boost-" + Guid.NewGuid().ToString("N");
        foreach (var text in new[] { "outro", pipe + " --operacao CpuDriverRemove", $"\"{pipe}\" x", "--operacao CpuDriverRemove --regras - --simular False --canal " + pipe })
        {
            SensorTask.Run(text);
            var opened = false;
            for (var i = 0; i < 30 && !opened; i++)
            {
                await Task.Delay(50).ConfigureAwait(false);
                opened = IsOpen();
            }

            Expect(!opened, $"argumento recusado: {text.Replace(pipe, "<canal>")}");
        }

        Expect(Fails(SensorTask.Remove) && SensorTask.Exists, "sem administrador, a tarefa não pode ser apagada");
        using (var identity = WindowsIdentity.GetCurrent())
        {
            var user = identity.User!;
            Expect(Fails(() => SensorTask.Create(user, _directory)) && SensorTask.IsReady(_directory), "sem administrador, a tarefa não pode ser alterada");
        }

        Expect(Fails(() => File.WriteAllText(Path.Combine(_directory, "version.dll"), "")), "sem administrador, a pasta do programa não aceita arquivos");
        Expect(Fails(() => File.OpenWrite(Path.Combine(_directory, SensorTask.LauncherName)).Dispose()), "sem administrador, o iniciador não pode ser trocado");
    }

    private void Remove()
    {
        SensorTask.Remove();
        Expect(!SensorTask.Exists, "a tarefa foi removida");
        SensorTask.Remove();
        Expect(!SensorTask.IsReady(_directory), "remover de novo não falha");
    }

    private static bool Fails(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception e) when (SensorTask.IsExpected(e))
        {
            return true;
        }
    }

    private static bool IsOpen()
    {
        var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ElevatedProtocol.ExecutableName));
        foreach (var process in running) process.Dispose();
        return running.Length > 0;
    }

    private static async Task<bool> GoneAsync()
    {
        for (var i = 0; i < 60 && IsOpen(); i++) await Task.Delay(100).ConfigureAwait(false);
        return !IsOpen();
    }
}
