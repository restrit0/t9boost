using System.Runtime.InteropServices;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>
/// Define a cor e o desfoque atrás das janelas de pastas. O módulo do Explorador deixa o fundo delas transparente, mas usa uma cor fixa;
/// aqui o próprio Windows recebe a cor escolhida, sem nada carregado no Explorador. Só alcança janelas que o módulo marcou: quando ele
/// sai, é ele que devolve o fundo original.
/// </summary>
public static unsafe partial class FolderWindows
{
    /// <summary>Marca que o módulo deixa em cada janela em que está atuando.</summary>
    private const string Mark = "windhawk_background_effect-windows-11-file-explorer-styler";

    /// <returns>Quantas janelas receberam o fundo.</returns>
    public static int Paint(FolderFill fill)
    {
        const int transparentColor = 2, acrylicBlur = 4, useColor = 2, accentPolicy = 19;
        var policy = new Accent { State = fill.Blur ? acrylicBlur : transparentColor, Flags = fill.Blur ? 0 : useColor, Color = fill.Color };
        var data = new CompositionData { Attribute = accentPolicy, Data = &policy, Size = (nuint)sizeof(Accent) };
        var painted = 0;
        foreach (var window in Marked())
            if (SetWindowCompositionAttribute(window, &data) != 0) painted++;
        return painted;
    }

    public static void Probe(int state, int flags, uint color)
    {
        var policy = new Accent { State = state, Flags = flags, Color = color };
        var data = new CompositionData { Attribute = 19, Data = &policy, Size = (nuint)sizeof(Accent) };
        foreach (var window in Marked()) _ = SetWindowCompositionAttribute(window, &data);
    }

    public static bool IsAnyOpen => FindWindowEx(0, 0, "CabinetWClass", null) != 0;

    /// <summary>Janelas de pastas em que o módulo está atuando agora.</summary>
    public static IReadOnlyList<nint> Marked()
    {
        List<nint> found = [];
        nint window = 0;
        while (found.Count < 256 && (window = FindWindowEx(0, window, "CabinetWClass", null)) != 0)
            if (GetProp(window, Mark) != 0) found.Add(window);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Accent
    {
        public int State, Flags;
        public uint Color;
        public int Animation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionData
    {
        public int Attribute;
        public Accent* Data;
        public nuint Size;
    }

    [LibraryImport("user32.dll")]
    private static partial int SetWindowCompositionAttribute(nint window, CompositionData* data);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string type, string? title);

    [LibraryImport("user32.dll", EntryPoint = "GetPropW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetProp(nint window, string name);
}
