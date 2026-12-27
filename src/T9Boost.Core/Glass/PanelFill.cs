namespace T9Boost.Core.Glass;

/// <summary>
/// Fundo do painel flutuante quando ele acompanha a barra de tarefas. Vem das mesmas preferências do Windows Glass: não há ajuste próprio.
/// Só cor, opacidade, desfoque e borda passam para o painel; tamanho, forma e posição continuam os dele.
/// </summary>
/// <param name="Opacity">De 0 a 100. Vale só para o fundo: textos, números e ícones continuam inteiros.</param>
/// <param name="Blur">A mesma intensidade pedida para a barra. Zero é sem desfoque.</param>
/// <param name="HasEdge">Borda clara de vidro, só quando a barra também a tem: flutuante e com fundo.</param>
public readonly record struct PanelFill(byte Red, byte Green, byte Blue, int Opacity, int Blur, bool HasEdge)
{
    /// <summary>Opacidade mínima quando o desfoque pedido não pode ser mostrado: a mesma dos menus da barra.</summary>
    public const int VisibleWithoutBlur = 60;

    // Cinza médio: clareia um fundo preto e escurece um fundo branco, então aparece nos dois.
    private const double Veil = 0.14, VeilTone = 128;

    /// <summary>
    /// Cor final, no formato 0xAARRGGBB: a da barra sobre um véu leve. Desfocar um fundo liso não muda nada nele, e sem o véu o painel
    /// sumiria, só com as letras. Quanto maior a opacidade escolhida, menos o véu participa.
    /// </summary>
    public uint Argb
    {
        get
        {
            var tint = Opacity / 100.0;
            var veil = (1 - tint) * Veil;
            var alpha = tint + veil;
            return ((uint)Math.Round(alpha * 255) << 24) | (Mix(Red) << 16) | (Mix(Green) << 8) | Mix(Blue);

            uint Mix(byte color) => (uint)Math.Round(((color * tint) + (VeilTone * veil)) / alpha);
        }
    }

    /// <summary>O texto claro do painel só serve sobre um fundo escuro.</summary>
    public bool IsDark => Red + Green + Blue < 3 * 128;

    /// <param name="dark">Tema da barra de tarefas.</param>
    /// <param name="transparency">"Efeitos de transparência" do Windows, que também param na economia de energia. Sem eles, o que teria desfoque fica com a cor inteira, como no resto do Windows.</param>
    /// <param name="suspended">O desfoque ao vivo está parado, porque um jogo está na frente com a suspensão ligada.</param>
    /// <returns>Nulo quando o painel deve ficar com a aparência original: Windows Glass desativado ou barra original.</returns>
    public static PanelFill? For(GlassSettings settings, bool dark, bool transparency = true, bool suspended = false)
    {
        if (!settings.Enabled || !settings.Parts.Contains(GlassPart.Taskbar)) return null;
        var dock = settings.Dock.Normalize();
        var (red, green, blue) = dock.ColorIn(dark);
        var solid = dock.Blur > 0 && !transparency;
        var fill = new PanelFill(red, green, blue, solid ? 100 : dock.Opacity, solid ? 0 : dock.Blur, dock.Enabled && dock.HasBackground && dock.Mode != TaskbarMode.DarkDock);
        return suspended ? fill.WithoutBlur() : fill;
    }

    /// <summary>
    /// A troca quando o desfoque pedido não pode aparecer. É ele que forma o vidro com pouca opacidade: tirar só ele deixaria letras soltas
    /// na tela. Quem escolheu ficar sem desfoque continua exatamente com o que pediu.
    /// </summary>
    public PanelFill WithoutBlur() => Blur == 0 ? this : this with { Opacity = Math.Max(Opacity, VisibleWithoutBlur), Blur = 0 };
}
