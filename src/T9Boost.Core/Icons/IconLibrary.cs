using System.Buffers.Binary;

namespace T9Boost.Core.Icons;

/// <summary>
/// Monta uma biblioteca do Windows que só contém ícones, com os mesmos números da original. Não tem código nem ponto de entrada:
/// o Windows só consegue abri-la como dados.
/// </summary>
public static class IconLibrary
{
    private const int IconType = 3, GroupType = 14, Language = 1033;
    private const int HeaderSize = 0x200, Section = 0x1000, FileAlign = 0x200, OptionalHeaderSize = 240;

    /// <summary>Um arquivo .ico só com o tamanho pedido: abrir o original descompactaria os dez tamanhos para usar um.</summary>
    /// <param name="size">Um dos tamanhos do arquivo, abaixo de 256.</param>
    public static byte[] Single(byte[] file, int size)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var entry = file.AsSpan(6 + (16 * i), 16);
            if (entry[0] != size) continue;
            var content = file.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), BinaryPrimitives.ReadInt32LittleEndian(entry[8..]));
            var single = new byte[22 + content.Length];
            file.AsSpan(0, 4).CopyTo(single);
            single[4] = 1;
            entry[..12].CopyTo(single.AsSpan(6));
            single[18] = 22;
            content.CopyTo(single.AsSpan(22));
            return single;
        }

        throw new InvalidOperationException($"O desenho não tem o tamanho {size}.");
    }

    /// <param name="groups">Número do ícone na biblioteca e o conteúdo de um arquivo .ico.</param>
    /// <param name="arm64">Só identifica a arquitetura; o conteúdo é o mesmo.</param>
    public static byte[] Build(IReadOnlyDictionary<int, byte[]> groups, bool arm64 = false)
    {
        var icons = new SortedDictionary<int, byte[]>();
        var directories = new SortedDictionary<int, byte[]>();
        foreach (var (group, file) in groups)
        {
            var count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
            var directory = new byte[6 + (14 * count)];
            file.AsSpan(0, 6).CopyTo(directory);
            for (var i = 0; i < count; i++)
            {
                var entry = file.AsSpan(6 + (16 * i), 16);
                var id = icons.Count + 1;
                icons[id] = file.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(entry[12..]), BinaryPrimitives.ReadInt32LittleEndian(entry[8..])).ToArray();
                entry[..12].CopyTo(directory.AsSpan(6 + (14 * i)));
                BinaryPrimitives.WriteUInt16LittleEndian(directory.AsSpan(6 + (14 * i) + 12), (ushort)id);
            }

            directories[group] = directory;
        }

        return Wrap(Resources([(IconType, icons), (GroupType, directories)]), arm64);
    }

    /// <summary>A árvore de recursos do formato PE: tipo, número e idioma, com os dados no fim.</summary>
    private static byte[] Resources((int Type, SortedDictionary<int, byte[]> Items)[] types)
    {
        var total = types.Sum(t => t.Items.Count);
        int names = 16 + (8 * types.Length), languages = names + types.Sum(t => 16 + (8 * t.Items.Count)), entries = languages + (24 * total), data = entries + (16 * total);
        var size = types.SelectMany(t => t.Items.Values).Aggregate(data, (at, d) => at + Align(d.Length, 8));
        var bytes = new byte[size];
        Directory(0, types.Length);
        for (var t = 0; t < types.Length; t++)
        {
            Entry(16 + (8 * t), types[t].Type, names | int.MinValue);
            Directory(names, types[t].Items.Count);
            var row = names + 16;
            foreach (var (id, content) in types[t].Items)
            {
                Entry(row, id, languages | int.MinValue);
                Directory(languages, 1);
                Entry(languages + 16, Language, entries);
                Write(entries, Section + data);
                Write(entries + 4, content.Length);
                content.CopyTo(bytes, data);
                row += 8;
                languages += 24;
                entries += 16;
                data += Align(content.Length, 8);
            }

            names += 16 + (8 * types[t].Items.Count);
        }

        return bytes;

        void Directory(int at, int count) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + 14), (ushort)count);
        void Write(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), value);
        void Entry(int at, int id, int target)
        {
            Write(at, id);
            Write(at + 4, target);
        }
    }

    private static byte[] Wrap(byte[] resources, bool arm64)
    {
        var raw = Align(resources.Length, FileAlign);
        var file = new byte[HeaderSize + raw];
        file[0] = (byte)'M';
        file[1] = (byte)'Z';
        Write(0x3C, 0x40);
        Write(0x40, 0x00004550); // "PE"
        Short(0x44, arm64 ? 0xAA64 : 0x8664);
        Short(0x46, 1);
        Short(0x54, OptionalHeaderSize);
        Short(0x56, 0x2022); // Biblioteca de 64 bits, sem código para executar.
        const int optional = 0x58;
        Short(optional, 0x20B);
        Write(optional + 8, raw);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(optional + 24), 0x180000000);
        Write(optional + 32, Section);
        Write(optional + 36, FileAlign);
        Short(optional + 40, 6);
        Short(optional + 48, 6);
        Write(optional + 56, Section + Align(resources.Length, Section));
        Write(optional + 60, HeaderSize);
        Short(optional + 68, 2);
        Short(optional + 70, 0x0160); // Compatível com endereços aleatórios e com a proteção contra execução de dados.
        Write(optional + 108, 16);
        Write(optional + 112 + 16, Section);
        Write(optional + 112 + 20, resources.Length);
        const int section = optional + OptionalHeaderSize;
        ".rsrc"u8.CopyTo(file.AsSpan(section));
        Write(section + 8, resources.Length);
        Write(section + 12, Section);
        Write(section + 16, raw);
        Write(section + 20, HeaderSize);
        Write(section + 36, 0x40000040); // Dados, somente leitura.
        resources.CopyTo(file, HeaderSize);
        return file;

        void Write(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        void Short(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), (ushort)value);
    }

    private static int Align(int value, int to) => (value + to - 1) / to * to;
}
