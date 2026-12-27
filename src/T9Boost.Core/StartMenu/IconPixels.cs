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
    /// O lugar de um desenho pequeno, sozinho no meio da imagem, ou nulo quando ele já ocupa o espaço. Um ícone pequeno demais para o tamanho
    /// pedido chega assim, com ou sem uma moldura junto à borda, que muda de cor com o tema do Windows e por isso não entra na conta.
    /// </summary>
    public static (int X, int Y, int Size)? Small(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (width < 32 || height < 32) return null;
        int left = width, top = height, right = -1, bottom = -1, edge = Math.Max(2, Math.Min(width, height) * 8 / 100);
        for (var y = edge; y < height - edge; y++)
            for (var x = edge; x < width - edge; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] < 24) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }

        if (right < 0) return null;
        var size = Math.Max(right - left, bottom - top) + 1;
        if (size > Math.Min(width, height) * 55 / 100) return null;
        size = Math.Min(size + 2, Math.Min(width, height)); // Um ponto de folga: a borda suave não é cortada.
        return (Math.Clamp(((left + right + 1) / 2) - (size / 2), 0, width - size), Math.Clamp(((top + bottom + 1) / 2) - (size / 2), 0, height - size), size);
    }

    public static byte[] Cut(ReadOnlySpan<byte> pixels, int width, (int X, int Y, int Size) place)
    {
        var cut = new byte[place.Size * place.Size * 4];
        for (var y = 0; y < place.Size; y++) pixels.Slice((((place.Y + y) * width) + place.X) * 4, place.Size * 4).CopyTo(cut.AsSpan(y * place.Size * 4));
        return cut;
    }

    /// <summary>Duas imagens do mesmo tamanho com o mesmo desenho, a menos de arredondamentos.</summary>
    public static bool IsSame(ReadOnlySpan<byte> one, ReadOnlySpan<byte> other)
    {
        if (one.Length != other.Length || one.Length == 0) return false;
        long difference = 0;
        for (var i = 0; i < one.Length; i++) difference += Math.Abs(one[i] - other[i]);
        return difference < one.Length;
    }
}
