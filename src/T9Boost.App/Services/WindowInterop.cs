using System.Runtime.InteropServices;

namespace T9Boost.App.Services;

internal struct NativeRect
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

internal struct NativePoint
{
    public int X, Y;
}

/// <summary>Chamadas do Windows que as janelas do painel e dos widgets têm em comum.</summary>
internal static partial class WindowInterop
{
    public const int ExtendedStyle = -20, NoActivateOnClick = 3;
    public const long NoActivate = 0x08000000, ToolWindow = 0x80, ClickThrough = 0x20;
    public const uint KeepSize = 0x1, KeepPosition = 0x2, KeepOrder = 0x4, WithoutActivating = 0x10;
    public const int MouseActivate = 0x0021, PositionChanging = 0x0046, DisplayChange = 0x007E, ScaleChange = 0x02E0, SettingChange = 0x001A, WorkArea = 0x002F;
    public static readonly nint Bottom = 1, TopMost = -1, NotTopMost = -2;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    /// <summary>Botão esquerdo ou direito do mouse pressionado agora.</summary>
    public static bool IsMouseDown => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, in EmptyMouseInput input, int size);

    /// <summary>INPUT de 64 bits, do tipo mouse, sem movimento nem botão.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct EmptyMouseInput;

    /// <summary>
    /// Dá o teclado a uma janela do T9Boost que o usuário acabou de pedir. O Windows só permite isso a quem recebeu a última entrada; um
    /// evento de mouse vazio cumpre a regra quando o pedido veio de um canto da tela, sem clique.
    /// </summary>
    public static void TakeFocus(nint window)
    {
        if (SetForegroundWindow(window)) return;
        _ = SendInput(1, default, 40);
        SetForegroundWindow(window);
    }
}
