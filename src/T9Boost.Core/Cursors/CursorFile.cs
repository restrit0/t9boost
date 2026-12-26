using System.Buffers.Binary;

namespace T9Boost.Core.Cursors;

/// <summary>Uma imagem de cursor: pixels BGRA, sem alfa pré-multiplicado, de cima para baixo.</summary>
public sealed record CursorImage(int Size, byte[] Pixels, int HotX, int HotY);

public sealed record CursorFileInfo(bool Animated, int Frames, int LargestSize);

/// <summary>Grava e confere arquivos .cur e .ani. A conferência é rigorosa: o arquivo importado será lido pelo próprio Windows.</summary>
public static class CursorFile
{
    public const int MaximumBytes = 8 * 1024 * 1024;
    private const int MaximumFrames = 400, MaximumImages = 64;

    /// <summary>Cursor parado, com a mesma imagem em vários tamanhos para o Windows escolher o mais próximo.</summary>
    public static byte[] Write(IReadOnlyList<CursorImage> images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)2);
        writer.Write((ushort)images.Count);
        var offset = 6 + (16 * images.Count);
        foreach (var image in images)
        {
            var length = 40 + image.Pixels.Length + (MaskStride(image.Size) * image.Size);
            writer.Write((byte)(image.Size >= 256 ? 0 : image.Size));
            writer.Write((byte)(image.Size >= 256 ? 0 : image.Size));
            writer.Write((ushort)0);
            writer.Write((ushort)image.HotX);
            writer.Write((ushort)image.HotY);
            writer.Write(length);
            writer.Write(offset);
            offset += length;
        }

        foreach (var image in images)
        {
            writer.Write(40);
            writer.Write(image.Size);
            writer.Write(image.Size * 2); // Cor e máscara.
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            for (var i = 0; i < 6; i++) writer.Write(0);
            for (var y = image.Size - 1; y >= 0; y--) writer.Write(image.Pixels, y * image.Size * 4, image.Size * 4);
            var row = new byte[MaskStride(image.Size)];
            for (var y = image.Size - 1; y >= 0; y--)
            {
                Array.Clear(row);
                for (var x = 0; x < image.Size; x++)
                    if (image.Pixels[(((y * image.Size) + x) * 4) + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                writer.Write(row);
            }
        }

        return stream.ToArray();
    }

    /// <param name="frames">Cada quadro é um cursor completo, como em <see cref="Write"/>.</param>
    /// <param name="rate">Duração de cada quadro em 1/60 de segundo.</param>
    public static byte[] WriteAnimated(IReadOnlyList<byte[]> frames, int rate)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var list = 4 + frames.Sum(f => 8 + f.Length + (f.Length % 2));
        writer.Write("RIFF"u8);
        writer.Write(4 + 8 + 36 + 8 + list);
        writer.Write("ACONanih"u8);
        writer.Write(36);
        foreach (var value in new[] { 36, frames.Count, frames.Count, 0, 0, 0, 0, rate, 1 }) writer.Write(value);
        writer.Write("LIST"u8);
        writer.Write(list);
        writer.Write("fram"u8);
        foreach (var frame in frames)
        {
            writer.Write("icon"u8);
            writer.Write(frame.Length);
            writer.Write(frame);
            if (frame.Length % 2 == 1) writer.Write((byte)0);
        }

        return stream.ToArray();
    }

    /// <summary>Confere a estrutura inteira. Nulo quando não é um cursor válido.</summary>
    public static CursorFileInfo? Inspect(ReadOnlySpan<byte> file)
    {
        if (file.Length is < 22 or > MaximumBytes) return null;
        if (!file.StartsWith("RIFF"u8)) return Largest(file, allowIcon: false) is { } size ? new(false, 1, size) : null;
        if (!file[8..].StartsWith("ACON"u8) || Size(file[4..]) is not { } total || total < 4 || total > file.Length - 8) return null;
        var (frames, steps, largest, hasHeader) = (0, 0, 0, false);
        var declared = 0;
        for (var rest = file.Slice(12, total - 4); rest.Length >= 8;)
        {
            if (Size(rest[4..]) is not { } length || length > rest.Length - 8) return null;
            var data = rest.Slice(8, length);
            if (rest.StartsWith("anih"u8))
            {
                // Um segundo cabeçalho, ou um de outro tamanho, é a marca de arquivos feitos para explorar falhas antigas do Windows.
                if (hasHeader || length != 36 || Size(data) != 36) return null;
                (declared, steps) = (Size(data[4..]) ?? 0, Size(data[8..]) ?? 0);
                if (declared is < 1 or > MaximumFrames || steps is < 1 or > MaximumFrames || (data[32] & 1) == 0) return null;
                hasHeader = true;
            }
            else if (rest.StartsWith("rate"u8) || rest.StartsWith("seq "u8))
            {
                if (!hasHeader || length != steps * 4) return null;
                if (rest.StartsWith("seq "u8))
                    for (var i = 0; i < steps; i++)
                        if (Size(data[(i * 4)..]) is not { } index || index >= declared) return null;
            }
            else if (rest.StartsWith("LIST"u8) && data.StartsWith("fram"u8))
            {
                for (var icons = data[4..]; icons.Length >= 8;)
                {
                    if (!icons.StartsWith("icon"u8) || Size(icons[4..]) is not { } bytes || bytes > icons.Length - 8 || Largest(icons.Slice(8, bytes), allowIcon: true) is not { } size) return null;
                    largest = Math.Max(largest, size);
                    frames++;
                    icons = icons[Math.Min(icons.Length, 8 + bytes + (bytes % 2))..];
                }
            }

            rest = rest[Math.Min(rest.Length, 8 + length + (length % 2))..];
        }

        return hasHeader && frames == declared ? new(true, frames, largest) : null;
    }

    private static int MaskStride(int size) => (size + 31) / 32 * 4;

    private static int? Size(ReadOnlySpan<byte> data) => data.Length >= 4 && BinaryPrimitives.ReadInt32LittleEndian(data) is >= 0 and var value ? value : null;

    /// <summary>Lado da maior imagem de um .cur, com todos os deslocamentos conferidos. Quadros de um .ani podem ser ícones.</summary>
    private static int? Largest(ReadOnlySpan<byte> file, bool allowIcon)
    {
        if (file.Length < 22) return null;
        var type = BinaryPrimitives.ReadUInt16LittleEndian(file[2..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        if (BinaryPrimitives.ReadUInt16LittleEndian(file) != 0 || !(type == 2 || (allowIcon && type == 1)) || count is < 1 or > MaximumImages || file.Length < 6 + (16 * count)) return null;
        var largest = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = file.Slice(6 + (16 * i), 16);
            if (Size(entry[8..]) is not { } length || Size(entry[12..]) is not { } offset || length < 40 || offset < 6 + (16 * count) || (long)offset + length > file.Length) return null;
            var image = file.Slice(offset, length);
            int width, height;
            if (image.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) (width, height) = (BinaryPrimitives.ReadInt32BigEndian(image[16..]), BinaryPrimitives.ReadInt32BigEndian(image[20..]));
            else
            {
                (width, height) = (BinaryPrimitives.ReadInt32LittleEndian(image[4..]), BinaryPrimitives.ReadInt32LittleEndian(image[8..]) / 2);
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(image[14..]);
                if (Size(image) != 40 || bits is not (1 or 4 or 8 or 24 or 32) || Size(image[16..]) != 0 || width is < 1 or > 512 || height is < 1 or > 512) return null;
                var needed = 40L + (bits <= 8 ? 4 << bits : 0) + ((((long)width * bits) + 31) / 32 * 4 * height) + ((width + 31) / 32 * 4 * height);
                // Arquivos de 32 bits às vezes vêm sem a máscara. O Windows aceita.
                if (needed - (bits == 32 ? (width + 31) / 32 * 4 * height : 0) > length) return null;
            }

            if (width is < 1 or > 512 || height is < 1 or > 512) return null;
            largest = Math.Max(largest, Math.Max(width, height));
        }

        return largest;
    }
}
