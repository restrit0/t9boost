using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using T9Boost.Core.Experience;

namespace T9Boost.Windows.Desktop;

/// <param name="Path">Nulo quando o programa roda como administrador e não pode ser consultado.</param>
public sealed record WindowInfo(nint Handle, string App, string? Path, bool IsDesktop, bool CanMinimize, bool CanMaximize, bool IsMaximized);

public enum WindowCommand
{
    Minimize,
    Maximize,
    Restore,
    LeftHalf,
    RightHalf,
    Center,
    Close,
}

/// <summary>A janela em uso e as ações sobre ela, com os mesmos pedidos que os botões da própria janela fazem.</summary>
public static unsafe partial class ActiveWindow
{
    private const int Style = -16;
    private const long HasMinimize = 0x20000, HasMaximize = 0x10000;
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="own">Janela principal do T9Boost, a única dele que conta como programa em uso.</param>
    /// <returns>Nulo quando a janela da frente é outra do próprio T9Boost ou não há nenhuma.</returns>
    public static WindowInfo? Read(nint own = 0)
    {
        var window = Native.GetForegroundWindow();
        if (window == 0 || Native.GetWindowThreadProcessId(window, out var process) == 0 || (process == Environment.ProcessId && window != own)) return null;
        return Describe(window, process);
    }

    public static bool Exists(nint window) => IsWindow(window) != 0;

    /// <summary>Falso quando o Windows recusa, como em um programa aberto como administrador.</summary>
    public static bool Do(nint window, WindowCommand command)
    {
        if (!Exists(window)) return false;
        const uint systemCommand = 0x112;
        const nint minimize = 0xF020, maximize = 0xF030, restore = 0xF120, close = 0xF060;
        return command switch
        {
            WindowCommand.Minimize => PostMessage(window, systemCommand, minimize, 0) != 0,
            WindowCommand.Maximize => PostMessage(window, systemCommand, maximize, 0) != 0,
            WindowCommand.Restore => PostMessage(window, systemCommand, restore, 0) != 0,
            WindowCommand.Close => PostMessage(window, systemCommand, close, 0) != 0,
            _ => Arrange(window, command),
        };
    }

    public static void Focus(nint window)
    {
        if (Exists(window)) _ = SetForegroundWindow(window);
    }

    /// <summary>Onde a janela aparece de fato, sem a moldura invisível.</summary>
    public static Bounds? VisibleBounds(nint window)
    {
        const int frame = 9;
        Bounds r;
        return DwmGetWindowAttribute(window, frame, &r, sizeof(Bounds)) == 0 ? r : null;
    }

    /// <summary>O Windows informa que há um programa em tela cheia, uma apresentação ou um jogo.</summary>
    public static bool IsFullScreen
    {
        get
        {
            const int busy = 2, exclusive = 3, presentation = 4;
            return Native.SHQueryUserNotificationState(out var state) == 0 && state is busy or exclusive or presentation;
        }
    }

    private static bool Arrange(nint window, WindowCommand command)
    {
        const int normal = 1;
        const uint keepOrder = 4, async = 0x4000, keepSize = 1;
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GetMonitorInfo(MonitorFromWindow(window, 2), &info) == 0) return false;
        if (IsZoomed(window) != 0 || IsIconic(window) != 0) _ = ShowWindow(window, normal);
        Bounds outer;
        if (GetWindowRect(window, &outer) == 0) return false;
        var seen = VisibleBounds(window) ?? outer;
        var work = info.Work;
        if (command == WindowCommand.Center)
            return SetWindowPos(window, 0, work.Left + ((work.Width - outer.Width) / 2), work.Top + Math.Max(0, (work.Height - outer.Height) / 2), 0, 0, keepSize | keepOrder | async) != 0;
        var half = work.Width / 2;
        var left = command == WindowCommand.LeftHalf ? work.Left : work.Left + half;
        // A moldura invisível fica para fora do espaço, para a janela encostar de verdade nas bordas.
        return SetWindowPos(window, 0, left - (seen.Left - outer.Left), work.Top - (seen.Top - outer.Top), half + (outer.Width - seen.Width), work.Height + (outer.Height - seen.Height), keepOrder | async) != 0;
    }

    private static WindowInfo Describe(nint window, uint process)
    {
        var name = stackalloc char[64];
        var type = new string(name, 0, GetClassName(window, name, 64));
        var desktop = type is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        var path = ProcessProbe.PathOf(process);
        var style = (long)GetWindowLongPtr(window, Style);
        // Os aplicativos da Loja aparecem dentro de uma moldura comum do Windows; o nome é o do título.
        var app = desktop ? "Área de trabalho" : type == "ApplicationFrameWindow" ? Title(window) : path is null ? Title(window) : Names.GetOrAdd(path, NameOf);
        return new(window, app.Length == 0 ? "Aplicativo" : app, path, desktop, !desktop && (style & HasMinimize) != 0, !desktop && (style & HasMaximize) != 0, IsZoomed(window) != 0);
    }

    private static string NameOf(string path)
    {
        if (Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return "Explorador de Arquivos";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileDescription?.Trim() is { Length: > 0 and <= 40 } description) return description;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Fica o nome do arquivo.
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    private static string Title(nint window)
    {
        var text = stackalloc char[128];
        var title = new string(text, 0, GetWindowText(window, text, 128)).Trim();
        return title.Length > 40 ? title[..39] + "…" : title;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Bounds Whole, Work;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    private static partial int IsWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsZoomed(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, Bounds* area);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint fallback);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(nint window, char* name, int length);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static partial int GetWindowText(nint window, char* text, int length);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint window, int attribute, void* value, int size);
}
