namespace T9Boost.Core.Glass;

/// <summary>
/// Fundo do painel flutuante quando ele acompanha a barra de tarefas. Vem das mesmas preferências do Windows Glass: não há ajuste próprio.
/// Só cor, opacidade, desfoque e borda passam para o painel; tamanho, forma e posição continuam os dele.
/// </summary>
/// <param name="Opacity">De 0 a 100. Vale só para o fundo: textos, números e ícones continuam inteiros.</param>
/// <param name="Blur">De 0, sem desfoque, a 1, o desfoque inteiro do Windows.</param>
/// <param name="HasEdge">Borda clara de vidro, nos mesmos modos em que a barra a tem.</param>
public readonly record struct PanelFill(byte Red, byte Green, byte Blue, int Opacity, double Blur, bool HasEdge)
{
    /// <summary>A partir daqui, o desfoque do Windows aparece inteiro. Ele tem uma intensidade só; abaixo disso, entra misturado ao fundo nítido.</summary>
    private const double FullBlur = 15;

    /// <summary>O texto claro do painel só serve sobre um fundo escuro.</summary>
    public bool IsDark => Red + Green + Blue < 3 * 128;

    /// <param name="dark">Tema da barra de tarefas.</param>
    /// <param name="transparency">"Efeitos de transparência" do Windows. Sem eles, o que teria desfoque fica com a cor inteira, como no resto do Windows.</param>
    /// <param name="suspended">Durante um jogo com a suspensão ligada, sai só o desfoque ao vivo: a cor e a opacidade não custam nada.</param>
    /// <returns>Nulo quando o painel deve ficar com a aparência original: Windows Glass desativado ou barra original.</returns>
    public static PanelFill? For(GlassSettings settings, bool dark, bool transparency = true, bool suspended = false)
    {
        if (!settings.Enabled || !settings.Parts.Contains(GlassPart.Taskbar)) return null;
        var dock = settings.Dock.Normalize();
        var (red, green, blue) = dock.ColorIn(dark);
        var solid = dock.Blur > 0 && !transparency;
        return new(red, green, blue, solid ? 100 : dock.Opacity, solid || suspended ? 0 : Math.Min(1, dock.Blur / FullBlur), dock.HasBackground && dock.Mode != TaskbarMode.DarkDock);
    }
}
