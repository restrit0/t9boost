using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace T9Boost.App.Services;

/// <summary>Ícone na bandeja do sistema pela API do Windows, sem carregar o Windows Forms.</summary>
public sealed unsafe partial class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8001;
    private const uint Add = 0, Modify = 1, Delete = 2;
    private readonly HwndSource _window;
    private readonly nint _icon;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly ContextMenu _menu;
    private readonly Action _open;
    private string _tooltip = "T9Boost";
    private bool _disposed;

    public TrayIcon(ContextMenu menu, Action open)
    {
        (_menu, _open) = (menu, open);
        _window = new HwndSource(new HwndSourceParameters("T9BoostBandeja") { Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Hook);
        _icon = LoadApplicationIcon();
        Send(Add, null, null);
    }

    public event Action? NotificationClicked;

    public string Tooltip
    {
        set
        {
            _tooltip = value.Length > 120 ? value[..120] : value;
            Send(Modify, null, null);
        }
    }

    public void Notify(string title, string text) => Send(Modify, title, text);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Send(Delete, null, null);
        _window.Dispose();
        if (_icon != 0) DestroyIcon(_icon);
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == CallbackMessage)
        {
            switch ((int)lParam & 0xFFFF)
            {
                case 0x0202: // WM_LBUTTONUP
                    _open();
                    break;
                case 0x0205: // WM_RBUTTONUP
                    SetForegroundWindow(_window.Handle); // Sem isso o menu não fecha ao clicar fora.
                    _menu.IsOpen = true;
                    break;
                case 0x0405: // NIN_BALLOONUSERCLICK
                    NotificationClicked?.Invoke();
                    break;
            }

            handled = true;
        }
        else if (message == _taskbarCreated)
        {
            Send(Add, null, null); // O Explorador reiniciou.
        }

        return 0;
    }

    private void Send(uint operation, string? title, string? text)
    {
        var data = new NotifyIconData { Size = (uint)sizeof(NotifyIconData), Window = _window.Handle, Id = 1, Flags = 0x1 | 0x2 | 0x4, Callback = CallbackMessage, Icon = _icon };
        Copy(_tooltip, data.Tip, 128);
        if (title is not null)
        {
            data.Flags |= 0x10;
            Copy(title, data.InfoTitle, 64);
            Copy(text ?? "", data.Info, 256);
        }

        Shell_NotifyIcon(operation, ref data);
    }

    private static void Copy(string text, char* target, int capacity)
    {
        var length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(target, capacity));
        target[length] = '\0';
    }

    private static nint LoadApplicationIcon()
    {
        nint small = 0;
        ExtractIconEx(Environment.ProcessPath!, 0, 0, (nint)(&small), 1);
        return small;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconEx(string file, int index, nint large, nint small, uint count);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
