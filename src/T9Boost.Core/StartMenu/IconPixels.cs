namespace T9Boost.Core.StartMenu;

/// <summary>Conserta o que o Windows entrega como imagem de um ícone. Pontos em azul, verde, vermelho e opacidade.</summary>
public static class IconPixels
{
    /// <summary>
    /// A tela espera a cor já multiplicada pela opacidade, e o Windows entrega muitos ícones com a cor inteira: sem a conta, sobra um contorno
    /// claro nas bordas. Um único ponto com mais cor do que opacidade mostra que é o caso; um ícone que já vem pronto não muda.
    /// </summary>
    public static void Premultiply(Span<byte> pixels)
    {
        var straight = false;
        for (var i = 0; i + 3 < pixels.Length && !straight; i += 4) straight = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) > pixels[i + 3];
        if (!straight) return;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)(((pixels[i + c] * pixels[i + 3]) + 127) / 255);
    }

    /// <summary>
    /// O Windows desenha uma moldura clara em volta de um ícone pequeno demais para o tamanho pedido, com ele no centro. A moldura é uma linha
    /// inteira de uma cor só, com um vão transparente dos quatro lados antes do ícone.
    /// </summary>
    public static bool IsFramed(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < 32 || height < 32) return false;
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] < 24) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }

        const int gap = 4;
        if (right - left < width * 3 / 4 || bottom - top < height * 3 / 4) return false;
        var (filled, empty, all, inner) = (0, 0, 0, 0);
        for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
            {
                var away = Math.Min(Math.Min(x - left, right - x), Math.Min(y - top, bottom - y));
                var shown = pixels[(((y * width) + x) * 4) + 3] >= 24;
                if (away == 0) (all, filled) = (all + 1, filled + (shown ? 1 : 0));
                else if (away == gap) (inner, empty) = (inner + 1, empty + (shown ? 0 : 1));
            }

        return filled >= all * 0.9 && empty >= inner * 0.98;
    }
}
