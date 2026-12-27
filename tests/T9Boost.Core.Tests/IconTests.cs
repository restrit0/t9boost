using T9Boost.Core.Icons;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using Xunit;

namespace T9Boost.Core.Tests;

public sealed class IconTests : IDisposable
{
    private const string TrashKey = IconCatalog.Objects + IconCatalog.Trash + @"\DefaultIcon";
    private static readonly IconSlot Trash = new(TrashKey), Empty = new(TrashKey, "empty"), Full = new(TrashKey, "full"), Text = new(IconCatalog.Classes + @"txtfile\DefaultIcon"),
        Drive = new(IconCatalog.Classes + @"Applications\Explorer.exe\Drives\D\DefaultIcon"), Unknown = new(IconCatalog.Classes + @"Unknown\DefaultIcon");

    private readonly Sandbox _sandbox = new();
    private readonly FakeSystem _system = new();
    private readonly ChangeStore _changes;
    private readonly IconManager _manager;
    private readonly Dictionary<IconSlot, IconValue> _original;

    public IconTests()
    {
        _changes = new(new Database(Path.Combine(_sandbox.Root, "t.db")));
        _manager = new(_system, _changes, Path.Combine(_sandbox.Root, "Icones"), name => new MemoryStream([.. System.Text.Encoding.UTF8.GetBytes(name)]));
        _original = new(_system.Values);
    }

    public void Dispose() => _sandbox.Dispose();

    private sealed class FakeSystem : IIconSystem
    {
        public Dictionary<IconSlot, IconValue> Values { get; } = new()
        {
            [Trash] = new("%SystemRoot%\\System32\\imageres.dll,-54", true), [Empty] = new("%SystemRoot%\\System32\\imageres.dll,-55", true), [Full] = new("%SystemRoot%\\System32\\imageres.dll,-54", true),
            [Drive] = new(@"D:\meu.ico"),
        };

        public List<(char, DriveKind)> Units { get; } = [('C', DriveKind.System), ('D', DriveKind.Fixed)];
        public IconSlot? Refused { get; set; }
        public int Refreshes { get; private set; }
        public IconValue? Read(IconSlot slot) => Values.GetValueOrDefault(slot);
        public IReadOnlyList<(char Letter, DriveKind Kind)> Drives() => [.. Units];
        public string? TypeOf(string extension) => extension switch { ".txt" or ".log" => "txtfile", ".zip" => "CompressedFolder", _ => null };
        public IReadOnlyList<int> Explorer { get; set; } = [100];
        public IReadOnlyList<int> ExplorerIcons() => Explorer;
        public void Refresh() => Refreshes++;

        public void Write(IconSlot slot, IconValue? value)
        {
            if (slot == Refused) return;
            if (value is null) Values.Remove(slot);
            else Values[slot] = value;
        }
    }

    private string Icon(IconSlot slot) => Path.GetFileNameWithoutExtension(_system.Values[slot].Text.Split(',')[0]);

    [Fact]
    public void Um_clique_troca_todos_e_outro_devolve_exatamente_o_que_havia()
    {
        Assert.Equal(IconCondition.Original, _manager.Read());
        _manager.Apply();
        Assert.Equal(IconCondition.Applied, _manager.Read());
        Assert.Equal(("texto", "disco", "arquivo", "lixeira", "lixeira-cheia"), (Icon(Text), Icon(Drive), Icon(Unknown), Icon(Empty), Icon(Full)));
        Assert.Equal("lixeira-cheia", Icon(Trash)); // Estava cheia: o Windows só alterna o valor quando ela mudar.
        Assert.All(_system.Values.Values, v => Assert.True(File.Exists(v.Text.Split(',')[0])));
        _manager.Apply(); // De novo não transforma os nossos ícones em originais.
        Assert.Single(_changes.Active());
        Assert.True(_manager.Restore());
        Assert.Equal(_original.OrderBy(v => v.Key.ToString()), _system.Values.OrderBy(v => v.Key.ToString()));
        Assert.Equal(IconCondition.Original, _manager.Read());
        Assert.False(_manager.Restore());
        Assert.True(_system.Refreshes >= 3);
    }

    [Fact]
    public void A_lixeira_que_esvazia_depois_da_troca_volta_vazia()
    {
        _manager.Apply();
        _system.Values[Trash] = _system.Values[Empty]; // O que o Windows faz sozinho.
        Assert.Equal(IconCondition.Applied, _manager.Read());
        _manager.Restore();
        Assert.Equal(_original[Empty], _system.Values[Trash]);
    }

    [Fact]
    public void O_que_outro_programa_trocou_depois_nao_e_sobrescrito_na_volta()
    {
        _manager.Apply();
        _system.Values[Text] = new(@"C:\outro\bloco.ico");
        Assert.Equal(IconCondition.ChangedOutside, _manager.Read());
        Assert.False(_manager.Extend());
        _manager.Restore();
        Assert.Equal(@"C:\outro\bloco.ico", _system.Values[Text].Text);
        Assert.Equal(_original[Drive], _system.Values[Drive]);

        // Trocar todos de novo, a pedido, guarda essa escolha mais nova como o ponto de volta.
        _manager.Apply();
        _system.Values[Text] = new(@"C:\outro\novo.ico");
        _manager.Apply();
        _manager.Restore();
        Assert.Equal(@"C:\outro\novo.ico", _system.Values[Text].Text);
    }

    [Fact]
    public void Se_o_Windows_nao_confirma_tudo_volta_ao_que_era()
    {
        _system.Refused = Unknown;
        Assert.Throws<InvalidOperationException>(_manager.Apply);
        Assert.Equal(_original.OrderBy(v => v.Key.ToString()), _system.Values.OrderBy(v => v.Key.ToString()));
        Assert.Empty(_changes.Active());
        Assert.Equal(IconCondition.Original, _manager.Read());
    }

    [Fact]
    public void Um_disco_novo_recebe_o_icone_e_tambem_volta()
    {
        Assert.False(_manager.Extend()); // Nunca troca nada por conta própria.
        _manager.Apply();
        Assert.False(_manager.Extend());
        _system.Units.Add(('E', DriveKind.Removable));
        Assert.True(_manager.Extend());
        var unit = new IconSlot(IconCatalog.Classes + @"Applications\Explorer.exe\Drives\E\DefaultIcon");
        Assert.Equal("disco-externo", Icon(unit));
        Assert.Equal(IconCondition.Applied, _manager.Read());
        Assert.Single(_changes.Active());
        _manager.Restore();
        Assert.Equal(_original.OrderBy(v => v.Key.ToString()), _system.Values.OrderBy(v => v.Key.ToString()));
    }

    [Theory]
    [InlineData("txtfile", null, true)]
    [InlineData("WMP11.AssocFile.MP4", null, true)]
    [InlineData("AppX43hnxtbyyps62jhe9sqpdzxn1790zetc", "Microsoft.Windows.Photos_8wekyb3d8bbwe!App", true)]
    [InlineData("AppXabc", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", false)]
    [InlineData("AppXabc", null, false)]
    [InlineData("VLC.mp4", null, false)]
    [InlineData("Photoshop.JPEGFile.150", null, false)]
    [InlineData("MSEdgePDF", null, false)]
    public void Icones_de_programas_ficam_com_os_programas(string type, string? package, bool windows) => Assert.Equal(windows, IconCatalog.IsWindowsType(type, package));

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [Fact]
    public void Todo_icone_usado_tem_desenho_com_todos_os_tamanhos()
    {
        var folder = Path.Combine(Root(), "src", "T9Boost.App", "Assets", "Icones");
        var drawn = Directory.GetFiles(folder, "*.ico").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(IconCatalog.Icons.Select(i => i.Icon).Order(StringComparer.Ordinal), drawn);
        Assert.Subset(drawn.ToHashSet(), IconCatalog.Slots([('C', DriveKind.System), ('D', DriveKind.Fixed), ('E', DriveKind.Removable)], e => e).Values.ToHashSet());
        foreach (var name in drawn)
        {
            var bytes = File.ReadAllBytes(Path.Combine(folder, name + ".ico"));
            Assert.Equal((0, 1, 10), (BitConverter.ToUInt16(bytes, 0), BitConverter.ToUInt16(bytes, 2), BitConverter.ToUInt16(bytes, 4)));
            Assert.Equal([16, 20, 24, 32, 40, 48, 64, 96, 128, 0], Enumerable.Range(0, 10).Select(i => (int)bytes[6 + (16 * i)]));
            var last = 6 + (16 * 9);
            Assert.Equal(bytes.Length, BitConverter.ToInt32(bytes, last + 8) + BitConverter.ToInt32(bytes, last + 12));
        }
    }

    [Fact]
    public void A_amostra_abre_so_o_tamanho_pedido()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "src", "T9Boost.App", "Assets", "Icones"), "*.ico"))
        {
            var source = File.ReadAllBytes(file);
            foreach (var size in new[] { 48, 128 })
            {
                var single = IconLibrary.Single(source, size);
                Assert.Equal([0, 0, 1, 0, 1, 0, (byte)size], single[..7]);
                Assert.Equal(22, BitConverter.ToInt32(single, 18));
                Assert.Equal(single.Length - 22, BitConverter.ToInt32(single, 14));
                Assert.True(source.AsSpan().IndexOf(single.AsSpan(22)) > 0);
            }
        }
    }

    [Fact]
    public void Quem_ja_trocou_recebe_o_desenho_do_Explorador_na_atualizacao()
    {
        var (folder, assets) = (Path.Combine(_sandbox.Root, "Glass"), Path.Combine(Root(), "src", "T9Boost.App", "Assets", "Icones"));
        var manager = new IconManager(_system, _changes, Path.Combine(_sandbox.Root, "Icones"), name => File.OpenRead(Path.Combine(assets, name + ".ico")), folder);
        Assert.False(manager.RenewLibraries()); // Com os ícones originais, nada é preparado.
        Assert.False(Directory.Exists(folder));
        _system.Explorer = []; // A versão anterior não montava esta biblioteca.
        manager.Apply();
        Assert.Equal([Path.Combine(folder, IconCatalog.FolderLibrary)], Directory.GetFiles(folder));
        _system.Explorer = [100];
        Assert.True(manager.RenewLibraries());
        Assert.True(File.Exists(Path.Combine(folder, IconCatalog.ExplorerLibrary)));
        Assert.False(manager.RenewLibraries()); // Uma vez só.
        manager.Restore();
        Assert.False(manager.RenewLibraries());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_biblioteca_de_pastas_so_tem_icones_e_nenhum_codigo(bool arm64)
    {
        var folder = Path.Combine(Root(), "src", "T9Boost.App", "Assets", "Icones");
        var source = File.ReadAllBytes(Path.Combine(folder, "pasta.ico"));
        var library = IconLibrary.Build(new Dictionary<int, byte[]> { [3] = source, [4] = File.ReadAllBytes(Path.Combine(folder, "documentos.ico")) }, arm64);
        using var reader = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(library));
        var headers = reader.PEHeaders;
        Assert.True(headers.IsDll && headers.PEHeader!.AddressOfEntryPoint == 0 && headers.PEHeader.ImportTableDirectory.Size == 0);
        Assert.Equal(".rsrc", Assert.Single(headers.SectionHeaders).Name);
        Assert.Equal(arm64 ? System.Reflection.PortableExecutable.Machine.Arm64 : System.Reflection.PortableExecutable.Machine.Amd64, headers.CoffHeader.Machine);

        var section = reader.GetSectionData(".rsrc").GetContent().ToArray();
        var groups = Children(Children(0)[14]);
        Assert.Equal([3, 4], groups.Keys);
        var group = Data(Children(groups[3]).Single().Value);
        var icons = Children(Children(0)[3]);
        Assert.Equal(20, icons.Count);
        for (var i = 0; i < 10; i++)
        {
            var (length, offset) = (BitConverter.ToInt32(source, 6 + (16 * i) + 8), BitConverter.ToInt32(source, 6 + (16 * i) + 12));
            Assert.Equal(source.AsSpan(offset, length).ToArray(), Data(Children(icons[BitConverter.ToUInt16(group, 6 + (14 * i) + 12)]).Single().Value));
        }

        SortedDictionary<int, int> Children(int at) => new(Enumerable.Range(0, BitConverter.ToUInt16(section, (at & int.MaxValue) + 14)).ToDictionary(i => BitConverter.ToInt32(section, (at & int.MaxValue) + 16 + (8 * i)), i => BitConverter.ToInt32(section, (at & int.MaxValue) + 20 + (8 * i))));
        byte[] Data(int at) => section.AsSpan(BitConverter.ToInt32(section, at) - headers.SectionHeaders[0].VirtualAddress, BitConverter.ToInt32(section, at + 4)).ToArray();
    }
}
