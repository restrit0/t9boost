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
    public const int MouseActivate = 0x0021, PositionChanging = 0x0046, PositionChanged = 0x0047, SizeMessage = 0x0005, DisplayChange = 0x007E, ScaleChange = 0x02E0, SettingChange = 0x001A, WorkArea = 0x002F;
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

    public static bool IsKeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    /// <summary>Janelas principais deste tipo, como as barras de tarefas de cada monitor.</summary>
    public static IEnumerable<nint> WindowsOf(string type)
    {
        for (nint at = 0; (at = FindWindowEx(0, at, type, null)) != 0;) yield return at;
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string type, string? title);
}
