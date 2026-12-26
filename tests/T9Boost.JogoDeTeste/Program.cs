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
        var video = File.ReadAllText(arguments[0]);
        var milliseconds = 20 + (Value("setting.shaderquality") == 0 ? -8 : 0) + (Value("setting.videocfg_shadow_quality") < 3 ? 12 : 0);
        _ = TimeBeginPeriod(1);
        _ = new SyntheticGame(milliseconds, CancellationToken.None);
        Thread.Sleep(Timeout.Infinite);

        int Value(string key) => int.Parse(Regex.Match(video, $"\"{Regex.Escape(key)}\"\\s+\"(-?\\d+)\"").Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
    }

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint milliseconds);
}
