using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.StartMenu;

namespace T9Boost.Windows.StartMenu;

/// <summary>
/// Percebe o pedido para abrir o menu Iniciar, a tecla Windows sozinha ou o clique no botão Iniciar, e o entrega ao T9Boost no lugar do
/// menu original. Tudo acontece no processo do T9Boost, pelas funções documentadas do Windows: nada é carregado no Explorador nem gravado.
/// Se o T9Boost fechar, o Windows remove o que está aqui e o menu original volta sozinho.
/// </summary>
/// <remarks>
/// A tecla só é observada para saber se foi apertada sozinha; nenhuma outra é guardada, contada ou registrada. O mouse só é observado perto
/// da barra de tarefas. A linha é própria porque o Windows espera a resposta antes de entregar a tecla ao programa em uso.
/// </remarks>
public sealed unsafe partial class StartTrigger : IDisposable
{
    private const nint Mine = 0x54394D49; // Marca as teclas enviadas daqui, para não reagir a elas.
    private const int KeyboardHook = 13, MouseHook = 14, Near = 160, PollMs = 40, RenewMs = 60_000, AnswerMs = 1500;
    private const uint TimerMessage = 0x0113, QuitMessage = 0x0012, WakeMessage = 0x8001;
    private static StartTrigger? _current;
    private readonly Action<bool> _requested;
    private readonly Func<IReadOnlyList<(int Left, int Top, int Right, int Bottom)>> _buttons;
    private readonly WinKeyTap _tap = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile IReadOnlyList<(int Left, int Top, int Right, int Bottom)> _places = [];
    private volatile bool _paused, _stopping;
    private uint _id;
    private nint _keyboard, _mouse, _switch;
    private (int X, int Y) _pointer = (int.MinValue, 0);
    private bool _swallowUp;
    private int _reading;
    private long _placesAt, _renewedAt, _askedAt;

    /// <param name="requested">Chamado fora da linha da interface. Verdadeiro quando o pedido veio do mouse. Depois de mostrar o menu, responda com <see cref="Answered"/>.</param>
    /// <param name="buttons">Lugar de cada botão Iniciar na tela, em pixels. Chamado em segundo plano.</param>
    public StartTrigger(Action<bool> requested, Func<IReadOnlyList<(int Left, int Top, int Right, int Bottom)>> buttons)
    {
        (_requested, _buttons) = (requested, buttons);
        _thread = new Thread(Run) { IsBackground = true, Name = "T9Boost menu Iniciar", Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Durante um jogo: a tecla e o mouse deixam de ser observados e o menu original volta a responder.</summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (_id != 0) _ = PostThreadMessage(_id, WakeMessage, 0, 0);
        }
    }

    public bool IsActive => _keyboard != 0;

    /// <summary>A interface demorou e o menu original já foi aberto no lugar.</summary>
    public bool HasGivenUp => Interlocked.Read(ref _askedAt) < 0;

    /// <summary>Último lugar conhecido de cada botão Iniciar, em pixels da tela.</summary>
    public IReadOnlyList<(int Left, int Top, int Right, int Bottom)> Places => _places;

    /// <summary>A interface respondeu ao último pedido.</summary>
    public void Answered() => Interlocked.Exchange(ref _askedAt, 0);

    public void Dispose()
    {
        _stopping = true;
        if (_id != 0) _ = PostThreadMessage(_id, QuitMessage, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _ready.Dispose();
    }

    private void Run()
    {
        _current = this;
        _id = GetCurrentThreadId();
        Message message;
        _ = PeekMessage(&message, 0, 0, 0, 0); // Cria a fila antes de alguém enviar uma mensagem.
        Follow();
        _ready.Set();
        const uint desktopSwitch = 0x20;
        _switch = SetWinEventHook(desktopSwitch, desktopSwitch, 0, &OnDesktop, 0, 0, 0);
        _ = SetTimer(0, 0, PollMs, 0);
        while (!_stopping && GetMessage(&message, 0, 0, 0) > 0)
        {
            try
            {
                if (message.Id == WakeMessage) Follow();
                else if (message.Id == TimerMessage) Tick();
            }
            catch (Exception e) // Um erro aqui não pode deixar o usuário sem o menu: a linha segue e os ganchos continuam.
            {
                LocalLog.Error("Observação do menu Iniciar.", e);
            }

            _ = DispatchMessage(&message);
        }

        Unhook(ref _mouse);
        Unhook(ref _keyboard);
        if (_switch != 0) _ = UnhookWinEvent(_switch);
        _current = null;
    }

    private void Follow()
    {
        if (_paused)
        {
            Unhook(ref _mouse);
            Unhook(ref _keyboard);
            _tap.Reset();
            _swallowUp = false;
            return;
        }

        if (_keyboard == 0) Renew();
    }

    /// <summary>O Windows remove sem avisar o observador que um dia demorou a responder. Refazer de tempos em tempos evita que o menu pare de abrir.</summary>
    private void Renew()
    {
        Unhook(ref _keyboard);
        _keyboard = SetWindowsHookEx(KeyboardHook, &OnKeyboard, GetModuleHandle(0), 0);
        _renewedAt = Environment.TickCount64;
        if (_keyboard == 0) LocalLog.Warn($"A tecla Windows não pôde ser observada: erro {Marshal.GetLastPInvokeError()}.");
    }

    private void Tick()
    {
        // O pedido foi entregue, mas a interface não respondeu: o usuário não pode ficar sem menu.
        if (Interlocked.Read(ref _askedAt) is var asked && asked > 0 && Environment.TickCount64 - asked > AnswerMs)
        {
            Interlocked.Exchange(ref _askedAt, -1); // Até a interface voltar, tudo passa direto para o menu original.
            OpenOriginal();
        }

        if (_paused) return;
        if (Environment.TickCount64 - _renewedAt > RenewMs && !_tap.IsHeld) Renew();
        Point pointer;
        if (GetCursorPos(&pointer) == 0) return;
        var moved = (pointer.X, pointer.Y) != _pointer;
        _pointer = (pointer.X, pointer.Y);
        var near = _tap.IsHeld || (moved ? IsNearBar(pointer) : _mouse != 0);
        if (near && _mouse == 0) _mouse = SetWindowsHookEx(MouseHook, &OnMouse, GetModuleHandle(0), 0);
        else if (!near && !_swallowUp) Unhook(ref _mouse);
        if (_mouse != 0 && !_tap.IsHeld && Environment.TickCount64 - _placesAt > 700) ReadPlaces();
    }

    /// <summary>O botão muda de lugar quando um aplicativo entra ou sai da barra centralizada.</summary>
    public void ReadPlaces()
    {
        if (Interlocked.Exchange(ref _reading, 1) != 0) return;
        _placesAt = Environment.TickCount64;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                _places = _buttons();
            }
            catch (Exception e)
            {
                LocalLog.Warn($"Botão Iniciar não localizado: {e.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _reading, 0);
            }
        });
    }

    private static bool IsNearBar(Point p)
    {
        for (nint bar = 0; (bar = FindWindowEx(0, bar, "Shell_TrayWnd", null)) != 0;) if (Close(bar)) return true;
        for (nint bar = 0; (bar = FindWindowEx(0, bar, "Shell_SecondaryTrayWnd", null)) != 0;) if (Close(bar)) return true;
        return false;

        bool Close(nint bar)
        {
            Area r;
            return GetWindowRect(bar, &r) != 0 && p.X >= r.Left - Near && p.X < r.Right + Near && p.Y >= r.Top - Near && p.Y < r.Bottom + Near;
        }
    }

    [UnmanagedCallersOnly]
    private static nint OnKeyboard(int code, nint w, nint l)
    {
        var key = (KeyData*)l;
        // Uma falha dentro da resposta ao Windows encerraria o processo: aqui só há contas simples.
        if (code == 0 && _current is { } trigger && key->Extra != Mine && trigger.OnKey(key)) return 1;
        return CallNextHookEx(0, code, w, l);
    }

    private bool OnKey(KeyData* key)
    {
        const uint up = 0x80;
        var released = (key->Flags & up) != 0;
        var win = key->Key is WinKeyTap.Left or WinKeyTap.Right;
        var others = win && !released && (IsDown(0x11) || IsDown(0x12) || IsDown(0x10));
        if (!_tap.OnKey((int)key->Key, !released, others) || Interlocked.Read(ref _askedAt) < 0 || IsOriginalOpen()) return false;
        if (!ReleaseQuietly((ushort)key->Key)) return false; // Sem a troca, a tecla ficaria presa: o menu original abre.
        Ask(false);
        return true;
    }

    [UnmanagedCallersOnly]
    private static nint OnMouse(int code, nint w, nint l) => code == 0 && _current is { } trigger && trigger.OnButton((int)w, (MouseData*)l) ? 1 : CallNextHookEx(0, code, w, l);

    private bool OnButton(int message, MouseData* mouse)
    {
        const int move = 0x200, leftDown = 0x201, leftUp = 0x202;
        if (message == move) return false;
        _tap.Cancel();
        if (message == leftUp && _swallowUp)
        {
            _swallowUp = false;
            return true;
        }

        if (message != leftDown || Interlocked.Read(ref _askedAt) < 0 || !IsStartButton(mouse->Where) || IsOriginalOpen()) return false;
        _swallowUp = true;
        Ask(true);
        return true;
    }

    private bool IsStartButton(Point p)
    {
        foreach (var (left, top, right, bottom) in _places)
        {
            if (p.X < left || p.X >= right || p.Y < top || p.Y >= bottom) continue;
            // Outra janela pode estar por cima da barra.
            var type = stackalloc char[32];
            var length = GetClassName(GetAncestor(WindowFromPoint(p), 2), type, 32);
            return new ReadOnlySpan<char>(type, length) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        }

        return false;
    }

    private void Ask(bool byMouse)
    {
        Interlocked.CompareExchange(ref _askedAt, Environment.TickCount64, 0);
        ThreadPool.UnsafeQueueUserWorkItem(static state => state.Trigger._requested(state.Mouse), (Trigger: this, Mouse: byMouse), preferLocal: false);
    }

    /// <summary>O menu original ou a pesquisa do Windows já estão abertos: o toque é para fechá-los.</summary>
    private static bool IsOriginalOpen()
    {
        var front = GetForegroundWindow();
        var type = stackalloc char[32];
        if (new ReadOnlySpan<char>(type, GetClassName(front, type, 32)) is not "Windows.UI.Core.CoreWindow") return false;
        uint owner;
        _ = GetWindowThreadProcessId(front, &owner);
        return ProcessProbe.PathOf(owner) is { } path && Path.GetFileName(path) is "StartMenuExperienceHost.exe" or "SearchHost.exe" or "SearchApp.exe";
    }

    /// <summary>
    /// Solta a tecla Windows com outra tecla no meio, que é como o próprio Windows sabe que ela fazia parte de um atalho e não abre o menu.
    /// </summary>
    private static bool ReleaseQuietly(ushort win)
    {
        var mask = Mask();
        var keys = stackalloc Input[] { Key(mask, false), Key(mask, true), Key(win, true) };
        return SendInput(3, keys, sizeof(Input)) == 3;
    }

    /// <summary>
    /// Ctrl direita, que sozinha não faz nada em nenhum programa. Com "mostrar o ponteiro ao apertar Ctrl" ligado, a Shift direita; com as
    /// Teclas de Aderência ligadas, um código sem tecla, porque uma modificadora ficaria presa.
    /// </summary>
    private static ushort Mask()
    {
        var sticky = stackalloc uint[] { 8, 0 };
        if (SystemParametersInfo(0x003A, 8, sticky, 0) != 0 && (sticky[1] & 1) != 0) return 0xE8;
        var sonar = 0;
        return (ushort)(SystemParametersInfo(0x101C, 0, &sonar, 0) != 0 && sonar != 0 ? 0xA1 : 0xA3);
    }

    /// <summary>Abre o menu do Windows com o atalho dele, Ctrl+Esc.</summary>
    public static void OpenOriginal()
    {
        const ushort control = 0x11, escape = 0x1B;
        var keys = stackalloc Input[] { Key(control, false), Key(escape, false), Key(escape, true), Key(control, true) };
        _ = SendInput(4, keys, sizeof(Input));
    }

    /// <summary>
    /// O Windows só deixa trazer uma janela para a frente quem recebeu a última entrada do usuário. Um movimento de mouse vazio, enviado
    /// daqui, cumpre essa condição sem mover nada.
    /// </summary>
    public static void AllowForeground()
    {
        var nothing = new Input { Mouse = new() { Extra = Mine } };
        _ = SendInput(1, &nothing, sizeof(Input));
    }

    private static Input Key(ushort key, bool up) => new()
    {
        Type = 1, Keyboard = new() { Key = key, Scan = (ushort)MapVirtualKey(key, 0), Flags = (up ? 2u : 0) | (key is 0xA3 or WinKeyTap.Left or WinKeyTap.Right ? 1u : 0), Extra = Mine },
    };

    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [UnmanagedCallersOnly]
    private static void OnDesktop(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        if (_current is not { } trigger) return;
        trigger._tap.Reset();
        trigger._swallowUp = false;
    }

    private static void Unhook(ref nint hook)
    {
        if (hook != 0) _ = UnhookWindowsHookEx(hook);
        hook = 0;
    }

    private struct Point
    {
        public int X, Y;
    }

    private struct Area
    {
        public int Left, Top, Right, Bottom;
    }

    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public Point Where;
        public uint Private;
    }

#pragma warning disable CS0649 // Preenchidas pelo Windows.
    private struct KeyData
    {
        public uint Key, Scan, Flags, Time;
        public nint Extra;
    }

    private struct MouseData
    {
        public Point Where;
        public uint Data, Flags, Time;
        public nint Extra;
    }
#pragma warning restore CS0649

    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    private struct KeyInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MouseInput Mouse;
        [FieldOffset(8)] public KeyInput Keyboard;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial nint SetWindowsHookEx(int kind, delegate* unmanaged<int, nint, nint, nint> handler, nint module, uint thread);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hook, int code, nint w, nint l);

    [LibraryImport("user32.dll")]
    private static partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> handler, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(nint hook);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial nint GetModuleHandle(nint name);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(Message* message, nint window, uint first, uint last);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static partial int PeekMessage(Message* message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(Message* message);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    private static partial int PostThreadMessage(uint thread, uint message, nint w, nint l);

    [LibraryImport("user32.dll")]
    private static partial nint SetTimer(nint window, nint id, uint interval, nint handler);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(Point* point);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, Area* area);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string type, string? title);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint kind);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(nint window, char* name, int length);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, uint* process);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint key, uint kind);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static partial int SystemParametersInfo(uint action, uint parameter, void* value, uint flags);
}
