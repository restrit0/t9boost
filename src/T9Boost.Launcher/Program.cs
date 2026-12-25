using System.Diagnostics;

// Aberto pela tarefa do Agendador, já como administrador e sem aviso. O Windows monta o ambiente da tarefa com as variáveis do usuário, e
// algumas delas fazem o .NET carregar código alheio. Este programa é nativo e as descarta antes de abrir o processo administrativo, sempre
// na mesma operação de leitura. O único dado que vem de fora é o nome do canal.
if (args is not [var pipe] || !IsPipeName(pipe)) return 87; // ERROR_INVALID_PARAMETER

var folder = Path.GetDirectoryName(Environment.ProcessPath)!;
var system = Environment.SystemDirectory;
var windows = Path.GetDirectoryName(system)!;
var drive = Path.GetPathRoot(system)!.TrimEnd('\\');
var start = new ProcessStartInfo(Path.Combine(folder, "T9Boost.Elevado.exe"), $"--operacao CpuSensors --regras - --simular False --canal {pipe}")
{
    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = system,
};
start.Environment.Clear();
start.Environment["SystemDrive"] = drive;
start.Environment["SystemRoot"] = start.Environment["windir"] = windows;
start.Environment["ProgramData"] = drive + @"\ProgramData";
start.Environment["TEMP"] = start.Environment["TMP"] = Path.Combine(windows, "Temp");
start.Environment["PATH"] = system;
using var process = Process.Start(start);
return process is null ? 1 : 0;

static bool IsPipeName(string name)
{
    const string prefix = "T9Boost-";
    return name.Length == prefix.Length + 32 && name.StartsWith(prefix, StringComparison.Ordinal) && name.AsSpan(prefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;
}
