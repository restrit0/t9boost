using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace T9Boost.JogoDeTeste;

/// <summary>
/// Desenha com um custo por quadro que depende do arquivo gráfico, lido só ao abrir, como no jogo: shaders no mínimo aliviam o quadro e
/// sombras abaixo de 3 o pioram. O resultado certo de cada teste A/B é, portanto, conhecido.
/// </summary>
internal static partial class Program
{
    private static void Main(string[] arguments)
    {
        if (arguments is ["livre", var count, ..])
        {
            Free(count, arguments.Length > 2 ? int.Parse(arguments[2], System.Globalization.CultureInfo.InvariantCulture) : 0);
            return;
        }

        var video = File.ReadAllText(arguments[0]);
        var milliseconds = 20 + (Value("setting.shaderquality") == 0 ? -8 : 0) + (Value("setting.videocfg_shadow_quality") < 3 ? 12 : 0);
        _ = TimeBeginPeriod(1);
        _ = new SyntheticGame(milliseconds, CancellationToken.None);
        Thread.Sleep(Timeout.Infinite);

        int Value(string key) => int.Parse(Regex.Match(video, $"\"{Regex.Escape(key)}\"\\s+\"(-?\\d+)\"").Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Sem limite de quadros: qualquer custo do que está na tela aparece no ritmo. O arquivo recebe o total de quadros.</summary>
    /// <param name="milliseconds">Duração de cada quadro, quando o que se quer é um ritmo de jogo.</param>
    private static void Free(string count, int milliseconds)
    {
        if (milliseconds > 0) _ = TimeBeginPeriod(1);
        var game = new SyntheticGame(milliseconds, CancellationToken.None);
        while (true)
        {
            Thread.Sleep(100);
            File.WriteAllText(count + ".novo", $"{game.Frames} {System.Diagnostics.Stopwatch.GetTimestamp()}");
            File.Move(count + ".novo", count, overwrite: true);
        }
    }

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint milliseconds);
}
