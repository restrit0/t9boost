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

        if (arguments is ["limitado", var limit, ..])
        {
            if (arguments.Contains("nunca")) Limited(limit + ".console", onlyAtStart: false);
            else Limited(limit, onlyAtStart: arguments.Contains("abertura"));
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

    /// <summary>
    /// Como um jogo com a placa cheia: 100 FPS com uma engasgada a cada 20 quadros. Um limite menor, lido de um arquivo, deixa os quadros
    /// regulares. O ritmo certo é sempre conhecido.
    /// </summary>
    /// <param name="file">O do driver, ou, no jogo que nunca o obedece, o que faz o papel do console do próprio jogo.</param>
    /// <param name="onlyAtStart">O limite só é lido ao abrir, como em um driver que não o troca durante o jogo.</param>
    private static void Limited(string file, bool onlyAtStart)
    {
        const double natural = 10;
        var limit = Read(file, 0);
        var (due, asked, frame) = (0.0, 0L, 0);
        _ = TimeBeginPeriod(1);
        _ = new SyntheticGame(() =>
        {
            var held = Volatile.Read(ref limit) is > 0 and < 100 and var fps ? 1000.0 / fps : 0;
            due += held > 0 ? held : frame++ % 20 == 0 ? natural * 3 : natural * 17 / 19;
            var wait = (int)((long)due - asked);
            asked += wait;
            return wait;
        }, CancellationToken.None);
        while (true)
        {
            Thread.Sleep(100);
            if (!onlyAtStart) Volatile.Write(ref limit, Read(file, limit));
        }
    }

    /// <summary>Durante a gravação o arquivo pode estar em uso: vale o que já se sabia.</summary>
    private static int Read(string file, int known)
    {
        try
        {
            return int.TryParse(File.ReadAllText(file), System.Globalization.CultureInfo.InvariantCulture, out var fps) ? fps : known;
        }
        catch (IOException)
        {
            return known;
        }
    }

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint milliseconds);
}
