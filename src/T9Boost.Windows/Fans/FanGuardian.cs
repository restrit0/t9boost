using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Fans;

/// <summary>
/// Segundo processo administrativo, que só espera. Se o que controla as ventoinhas for encerrado à força, ele as coloca em 100%: o estado
/// original morreu com o outro processo, e a velocidade máxima é a única escolha segura até o computador reiniciar.
/// </summary>
public static class FanGuardian
{
    public const string Argument = "--vigia-das-ventoinhas";
    internal const string Done = "fim";

    /// <summary>Lado do vigia. A entrada fecha sozinha quando o outro processo termina, de qualquer forma que seja.</summary>
    public static int Run(TextReader input) => Run(input, Rescue);

    internal static int Run(TextReader input, Action<IReadOnlyList<string>> rescue)
    {
        var last = "";
        while (input.ReadLine() is { } line) last = line;
        if (last is Done or "") return 0;
        rescue(last.Split('|'));
        return 1;
    }

    private static void Rescue(IReadOnlyList<string> fans)
    {
        // Sem fechar o Computer no fim: isso devolveria o valor baixo que estava em vigor quando o vigia assumiu.
        var computer = new Computer(new BoardFans.SafeStart()) { IsMotherboardEnabled = true };
        computer.Open();
        if (computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard) is not { } board) return;
        var hardware = new BoardFans(board);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var pending = hardware.Read().Where(f => fans.Contains(f.Id) && f.CanControl && f.Percent is null or < 97).ToList();
            if (attempt > 0 && pending.Count == 0) return;
            foreach (var fan in attempt == 0 ? hardware.Read().Where(f => fans.Contains(f.Id)) : pending) hardware.Write(fan.Id, 100);
            Thread.Sleep(200);
        }
    }

    /// <summary>Lado de quem controla.</summary>
    internal sealed class Watch : IDisposable
    {
        private Process? _process;
        private string _last = "";

        /// <summary>Avisa antes de qualquer escrita quais conectores dependem deste processo.</summary>
        /// <exception cref="InvalidOperationException">Não há vigia: sem ele, nada é controlado.</exception>
        public void Cover(IReadOnlyList<string> fans)
        {
            var line = string.Join('|', fans.Order(StringComparer.Ordinal));
            if (line == _last && _process is null or { HasExited: false }) return;
            if (_process is null or { HasExited: true })
            {
                if (line.Length == 0)
                {
                    _last = "";
                    return;
                }

                _process?.Dispose();
                _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Argument) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, WorkingDirectory = AppContext.BaseDirectory })
                    ?? throw new InvalidOperationException("A proteção das ventoinhas não iniciou. Nada foi alterado.");
            }

            _process.StandardInput.WriteLine(line);
            _process.StandardInput.Flush();
            _last = line;
        }

        /// <summary>Tudo devolvido: o vigia pode sair sem fazer nada.</summary>
        public void Dispose()
        {
            if (_process is null) return;
            try
            {
                _process.StandardInput.WriteLine(Done);
                _process.StandardInput.Close();
                _process.WaitForExit(2000);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException)
            {
                LocalLog.Error("Encerramento do vigia das ventoinhas.", e);
            }

            _process.Dispose();
        }
    }
}
