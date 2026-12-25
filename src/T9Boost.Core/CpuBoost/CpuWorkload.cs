using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace T9Boost.Core.CpuBoost;

/// <summary>
/// Cálculo repetível usado no benchmark e no teste de estabilidade. Mistura inteiros e números reais em uma sequência caótica: um único
/// bit errado muda o resultado inteiro, por isso cada bloco é também uma prova de que o processador calculou certo.
/// </summary>
public static class CpuWorkload
{
    /// <summary>Mudar o cálculo muda a pontuação: resultados de versões diferentes nunca são comparados.</summary>
    public const int Version = 1;

    private const int Rounds = 60_000;

    /// <summary>Resultado correto de cada bloco. É o mesmo em qualquer processador de 64 bits.</summary>
    private static readonly ulong[] Expected =
    [
        0xD6720F895FFA772E, 0xA9F32040FB9FA4F4, 0x3936848632338D46, 0xF46971CD2F7485FB,
        0x482CF4BDAE3CEABC, 0xABB6D19214704769, 0x9340BF40D14BD008, 0x407CDC248D76728A,
    ];

    public static int Variants => Expected.Length;

    /// <summary>Executa um bloco e informa se o resultado está certo.</summary>
    public static bool Run(int variant) => Compute(variant) == Expected[variant];

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    internal static ulong Compute(int variant)
    {
        var hash = 0x9E3779B97F4A7C15UL * (ulong)(variant + 1);
        var seed = 0.1 + variant * 0.05;
        Vector256<double> one = Vector256<double>.One, rate = Vector256.Create(3.99, 3.98, 3.97, 3.96);
        var a = Vector256.Create(seed, seed + 0.011, seed + 0.022, seed + 0.033);
        Vector256<double> step = Vector256.Create(0.004), b = a + step, c = b + step, d = c + step, e = d + step, f = e + step;
        for (var i = 0; i < Rounds; i++)
        {
            a = rate * a * (one - a);
            b = rate * b * (one - b);
            c = rate * c * (one - c);
            d = rate * d * (one - d);
            e = rate * e * (one - e);
            f = rate * f * (one - f);
            hash ^= hash << 13;
            hash ^= hash >> 7;
            hash ^= hash << 17;
            hash += BitOperations.RotateLeft(hash, 23) * 0xD6E8FEB86659FD93UL;
        }

        foreach (var values in (ReadOnlySpan<Vector256<double>>)[a, b, c, d, e, f])
            for (var lane = 0; lane < 4; lane++) hash = (hash ^ BitConverter.DoubleToUInt64Bits(values[lane])) * 0x100000001B3UL;
        return hash;
    }
}

public enum LoadShape
{
    /// <summary>Uso total e constante.</summary>
    Continuous,

    /// <summary>Um núcleo por vez, trocando a cada dois segundos.</summary>
    Rotating,

    /// <summary>Uso total sempre no primeiro processador lógico.</summary>
    Pinned,

    /// <summary>Dois segundos em uso total e dois em repouso: exercita as mudanças de frequência e tensão.</summary>
    Pulsed,

    /// <summary>Pequenos trabalhos com longas pausas.</summary>
    Light,
}

public readonly record struct LoadTotals(long Blocks, long Errors, TimeSpan Elapsed)
{
    /// <summary>Blocos por segundo.</summary>
    public double Rate => Elapsed.TotalSeconds <= 0 ? 0 : Blocks / Elapsed.TotalSeconds;
}

/// <summary>Executa a carga em linhas próprias, abaixo da prioridade normal para que a interface continue respondendo.</summary>
/// <param name="pin">Prende a linha atual a um processador lógico; nulo solta. Fornecido pela parte que conhece o Windows.</param>
public sealed class CpuLoad(Action<int?>? pin = null)
{
    private long _errors;

    /// <summary>Erros de cálculo desde a criação, disponíveis durante a execução.</summary>
    public long Errors => Interlocked.Read(ref _errors);

    public async Task<LoadTotals> RunAsync(int threads, LoadShape shape, TimeSpan duration, CancellationToken cancellation)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);
        long blocks = 0, errors = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var finished = new Task[threads];
        for (var t = 0; t < threads; t++)
        {
            var index = t;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            finished[t] = done.Task;
            new Thread(() =>
            {
                try
                {
                    long mine = 0, wrong = 0;
                    var slot = -1;
                    for (var i = index; clock.Elapsed < duration && !cancellation.IsCancellationRequested; i++)
                    {
                        var second = clock.Elapsed.TotalSeconds;
                        if (shape == LoadShape.Pulsed && (int)(second / 2) % 2 == 1)
                        {
                            Thread.Sleep(20);
                            continue;
                        }

                        if (shape is LoadShape.Rotating or LoadShape.Pinned && (shape == LoadShape.Pinned ? 0 : (int)(second / 2)) is var next && next != slot)
                        {
                            slot = next;
                            pin?.Invoke(slot % Environment.ProcessorCount);
                        }

                        mine++;
                        if (!CpuWorkload.Run(i % CpuWorkload.Variants))
                        {
                            wrong++;
                            Interlocked.Increment(ref _errors);
                        }

                        if (shape == LoadShape.Light) Thread.Sleep(15);
                    }

                    if (slot >= 0) pin?.Invoke(null);
                    Interlocked.Add(ref blocks, mine);
                    Interlocked.Add(ref errors, wrong);
                    done.SetResult();
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Teste do processador" }.Start();
        }

        await Task.WhenAll(finished).ConfigureAwait(false);
        return new(blocks, errors, clock.Elapsed);
    }
}
