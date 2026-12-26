using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace T9Boost.App.Services;

/// <summary>Atalho escrito como "Ctrl+Shift+F10". Exige um modificador, para nunca tomar uma tecla usada sozinha em um jogo.</summary>
public static class HotkeyText
{
    private static readonly (ModifierKeys Key, string Name, uint Code)[] Modifiers = [(ModifierKeys.Control, "Ctrl", 2), (ModifierKeys.Alt, "Alt", 1), (ModifierKeys.Shift, "Shift", 4)];

    public static string? Format(ModifierKeys modifiers, Key key)
    {
        var allowed = key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F11 or Key.Home or Key.End or Key.Insert or Key.PageUp or Key.PageDown or Key.Space;
        var names = Modifiers.Where(m => modifiers.HasFlag(m.Key)).Select(m => m.Name).ToList();
        // Só Shift com uma letra ou com o espaço impediria de digitar maiúsculas em outros programas.
        if (!allowed || names.Count == 0 || modifiers == ModifierKeys.Shift && key is < Key.F1 or > Key.F11 && names is ["Shift"]) return null;
        return string.Join('+', names.Append(key is >= Key.D0 and <= Key.D9 ? key.ToString()[1..] : key.ToString()));
    }

    public static bool TryParse(string text, out uint modifiers, out uint virtualKey)
    {
        (modifiers, virtualKey) = (0, 0);
        var parts = text.Split('+');
        foreach (var part in parts[..^1])
        {
            if (Modifiers.FirstOrDefault(m => m.Name == part) is not { Code: > 0 } modifier) return false;
            modifiers |= modifier.Code;
        }

        var name = parts[^1].Length == 1 && char.IsAsciiDigit(parts[^1][0]) ? "D" + parts[^1] : parts[^1];
        if (modifiers == 0 || !Enum.TryParse<Key>(name, out var key)) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }
}

/// <summary>Atalho global pela função documentada RegisterHotKey. Não há gancho de teclado: o T9Boost só recebe essa combinação.</summary>
public sealed partial class GlobalHotkey : IDisposable
{
    private const int Message = 0x0312, Id = 1;
    private const uint NoRepeat = 0x4000;
    private readonly HwndSource _window;
    private readonly Action _pressed;
    private string _current = "";

    public GlobalHotkey(Action pressed)
    {
        _pressed = pressed;
        _window = new HwndSource(new HwndSourceParameters("T9Boost.Atalho") { ParentWindow = -3 /* somente mensagens */, WindowStyle = 0 });
        _window.AddHook(Hook);
    }

    public bool IsRegistered { get; private set; }

    /// <summary>Texto vazio remove o atalho.</summary>
    public void Set(string text)
    {
        if (text == _current) return;
        if (IsRegistered) UnregisterHotKey(_window.Handle, Id);
        _current = text;
        IsRegistered = HotkeyText.TryParse(text, out var modifiers, out var key) && RegisterHotKey(_window.Handle, Id, modifiers | NoRepeat, key);
    }

    public void Dispose()
    {
        if (IsRegistered) UnregisterHotKey(_window.Handle, Id);
        _window.Dispose();
    }

    private nint Hook(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message != Message || w != Id) return 0;
        handled = true;
        _pressed();
        return 0;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);
}
