using System.Collections.Concurrent;
using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

/// <summary>Percorre árvores de pastas com poucas threads de baixa prioridade, cancelamento e pausa.</summary>
internal static class ParallelWalk
{
    internal delegate void Visit(string directory, List<DirectoryItem> buffer, Action<string> enqueue);

    internal static void Run(IEnumerable<string> roots, int parallelism, IFilePlatform platform, PauseGate gate, CancellationToken cancellation, Visit visit)
    {
        using var queue = new BlockingCollection<string>(new ConcurrentStack<string>());
        var pending = 0;
        Exception? failure = null;

        void Enqueue(string directory)
        {
            Interlocked.Increment(ref pending);
            queue.Add(directory, CancellationToken.None);
        }

        foreach (var root in roots) Enqueue(root);
        if (pending == 0) return;

        var workers = Enumerable.Range(0, Math.Max(1, parallelism)).Select(i =>
        {
            var thread = new Thread(() =>
            {
                using var background = platform.BeginBackgroundWork();
                var buffer = new List<DirectoryItem>(256);
                foreach (var directory in queue.GetConsumingEnumerable())
                {
                    try
                    {
                        if (failure is null && !cancellation.IsCancellationRequested)
                        {
                            gate.Wait(cancellation);
                            visit(directory, buffer, Enqueue);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // O restante da fila é drenado sem ser visitado.
                    }
                    catch (Exception e)
                    {
                        Interlocked.CompareExchange(ref failure, e, null);
                    }
                    finally
                    {
                        if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
                    }
                }
            })
            { IsBackground = true, Name = $"T9Boost varredura {i}", Priority = ThreadPriority.BelowNormal };
            thread.Start();
            return thread;
        }).ToList();

        workers.ForEach(t => t.Join());
        cancellation.ThrowIfCancellationRequested();
        if (failure is not null) throw new InvalidOperationException("A análise foi interrompida por um erro inesperado.", failure);
    }
}
