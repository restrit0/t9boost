namespace T9Boost.Core.Common;

/// <summary>Permite suspender análises pesadas (por exemplo, enquanto um jogo está aberto) sem cancelá-las.</summary>
/// <param name="parent">Outra pausa que também vale para esta: a do usuário não pode liberar a que existe por causa de um jogo.</param>
public sealed class PauseGate(PauseGate? parent = null)
{
    private readonly ManualResetEventSlim _open = new(true);

    public static PauseGate AlwaysOpen { get; } = new();

    public bool IsPaused => !_open.IsSet || parent?.IsPaused == true;

    public void Pause() => _open.Reset();
    public void Resume() => _open.Set();

    public void Wait(CancellationToken cancellation)
    {
        _open.Wait(cancellation);
        parent?.Wait(cancellation);
    }
}
