namespace T9Boost.Core.Common;

/// <summary>Permite suspender análises pesadas (por exemplo, enquanto um jogo está aberto) sem cancelá-las.</summary>
public sealed class PauseGate
{
    private readonly ManualResetEventSlim _open = new(true);

    public static PauseGate AlwaysOpen { get; } = new();

    public bool IsPaused => !_open.IsSet;

    public void Pause() => _open.Reset();
    public void Resume() => _open.Set();
    public void Wait(CancellationToken cancellation) => _open.Wait(cancellation);
}
