using System.Runtime.InteropServices;
using T9Boost.Core.Experience;

namespace T9Boost.Windows.Desktop;

/// <summary>
/// Reserva uma faixa no topo do monitor pelo recurso oficial de barras do Windows (SHAppBarMessage): as janelas maximizadas passam a
/// começar abaixo dela. Ao sair, o Windows devolve o espaço.
/// </summary>
public sealed unsafe partial class EdgeBar(nint window) : IDisposable
{
    /// <summary>Mensagem que o Windows envia à janela. O primeiro parâmetro é um dos valores abaixo.</summary>
    public const int Message = 0x8000 + 0x79;
    public const int PositionChanged = 1, FullScreen = 2;
    private const uint New = 0, Remove = 1, QueryPosition = 2, SetPosition = 3;
    private const uint Top = 1;

    /// <summary>Enviada a todas as janelas quando o Explorador reinicia: a reserva precisa ser refeita.</summary>
    public static readonly uint ExplorerRestarted = RegisterWindowMessage("TaskbarCreated");

    public bool IsReserved { get; private set; }

    /// <returns>Onde a barra deve ficar.</returns>
    public Bounds Reserve(Bounds screen, int height)
    {
        var data = Data();
        if (!IsReserved)
        {
            data.Callback = Message;
            IsReserved = SHAppBarMessage(New, &data) != 0;
        }

        data.Edge = Top;
        data.Area = screen with { Bottom = screen.Top + height };
        if (!IsReserved) return data.Area;
        _ = SHAppBarMessage(QueryPosition, &data); // Outra barra pode já ocupar o topo.
        data.Area = data.Area with { Bottom = data.Area.Top + height };
        _ = SHAppBarMessage(SetPosition, &data);
        return data.Area;
    }

    public void Release()
    {
        if (!IsReserved) return;
        var data = Data();
        _ = SHAppBarMessage(Remove, &data);
        IsReserved = false;
    }

    /// <summary>O Explorador que guardava a reserva não existe mais.</summary>
    public void Forget() => IsReserved = false;
    public void Dispose() => Release();

    private AppBarData Data() => new() { Size = (uint)sizeof(AppBarData), Window = window };

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size;
        public nint Window;
        public uint Callback, Edge;
        public Bounds Area;
        public nint Extra;
    }

    [LibraryImport("shell32.dll")]
    private static partial nuint SHAppBarMessage(uint message, AppBarData* data);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);
}
