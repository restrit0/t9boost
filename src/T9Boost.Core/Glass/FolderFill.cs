namespace T9Boost.Core.Glass;

/// <summary>
/// Fundo das janelas de pastas quando elas acompanham a barra de tarefas: a mesma opacidade e a mesma cor. O desfoque do Windows para
/// janelas tem uma intensidade só, então ele é ligado ou desligado.
/// </summary>
/// <param name="Opacity">De 0 a 100. Vale só para o fundo: textos e ícones continuam inteiros.</param>
public readonly record struct FolderFill(byte Red, byte Green, byte Blue, int Opacity, bool Blur)
{
    /// <summary>Nulo quando as pastas não acompanham a barra: uma das duas está fora do Windows Glass.</summary>
    public static FolderFill? For(GlassSettings settings, bool dark)
    {
        if (!settings.Parts.Contains(GlassPart.Explorer) || !settings.Parts.Contains(GlassPart.Taskbar)) return null;
        var dock = settings.Dock.Normalize();
        // As cores que o Windows usa na barra em cada tema. O tom do dock escuro só serve às pastas no tema escuro: no claro, o texto é preto.
        var (red, green, blue) = !dark ? ((byte)0xE6, (byte)0xE6, (byte)0xE6) : dock.Mode == TaskbarMode.DarkDock ? ((byte)0x0B, (byte)0x0C, (byte)0x10) : ((byte)0x1F, (byte)0x1F, (byte)0x1F);
        return new(red, green, blue, dock.Opacity, dock.Blur > 0);
    }

    /// <summary>Cor no formato do Windows, com a opacidade no byte mais alto. Com desfoque, zero faria o Windows ignorar o pedido.</summary>
    public uint Color => ((uint)Math.Max(Blur ? 1 : 0, (int)Math.Round(Opacity * 2.55)) << 24) | ((uint)Blue << 16) | ((uint)Green << 8) | Red;
}
