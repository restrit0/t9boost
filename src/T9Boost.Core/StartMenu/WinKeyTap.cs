namespace T9Boost.Core.StartMenu;

/// <summary>
/// Reconhece a tecla Windows apertada e solta sozinha, o gesto que abre o menu Iniciar. Qualquer outra tecla ou clique no meio é um atalho
/// do Windows ou de outro programa, e segue sem ser tocado.
/// </summary>
public sealed class WinKeyTap
{
    public const int Left = 0x5B, Right = 0x5C;
    private int _held;
    private bool _alone;

    public bool IsHeld => _held != 0;

    /// <param name="othersHeld">Ctrl, Alt ou Shift já estavam apertadas.</param>
    /// <returns>Verdadeiro ao soltar a tecla Windows depois de um toque sozinho.</returns>
    public bool OnKey(int key, bool down, bool othersHeld)
    {
        if (key is not (Left or Right))
        {
            if (down) _alone = false;
            return false;
        }

        if (down)
        {
            if (_held == 0) (_held, _alone) = (key, !othersHeld);
            else if (_held != key) _alone = false;
            return false;
        }

        if (_held != key) return false;
        _held = 0;
        return _alone;
    }

    /// <summary>Clique ou roda do mouse com a tecla apertada.</summary>
    public void Cancel() => _alone = false;

    /// <summary>A sessão foi bloqueada ou a tela mudou: o que foi solto lá não chegou aqui.</summary>
    public void Reset() => (_held, _alone) = (0, false);
}
