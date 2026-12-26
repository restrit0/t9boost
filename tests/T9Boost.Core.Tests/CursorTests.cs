using T9Boost.Core.Cursors;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Tests;

public sealed class CursorTests : IDisposable
{
    private readonly Sandbox _sandbox = new();
    private readonly FakeSystem _system = new();
    private readonly ChangeStore _changes;
    private readonly CursorManager _manager;
    private readonly string _directory;

    public CursorTests()
    {
        _directory = Path.Combine(_sandbox.Root, "Cursores");
        _changes = new(new Database(Path.Combine(_sandbox.Root, "t.db")));
        _manager = new(_system, _changes, _directory);
    }

    public void Dispose() => _sandbox.Dispose();

    private sealed class FakeSystem : ICursorSystem
    {
        public CursorState State { get; set; } = new(new Dictionary<CursorRole, CursorValue> { [CursorRole.Arrow] = new(@"D:\meu\seta.cur", false), [CursorRole.Hand] = new(@"%SystemRoot%\cursors\aero_link.cur", true) }, "Meu pacote", 1, 48, 2);
        public bool Refuses { get; set; }
        public int Reloads { get; private set; }
        public CursorState Read() => State;
        public void Write(CursorState state) => State = state;

        public bool Reload(int pixels)
        {
            Reloads++;
            if (!Refuses) return true;
            Refuses = false; // Só a troca falha: a volta ao anterior funciona.
            return false;
        }

        public bool CanLoad(string file) => !file.Contains("ruim", StringComparison.Ordinal);
        public bool Exists(string file) => true;
    }

    [Fact]
    public void Todos_os_desenhos_sao_cursores_validos_com_ponto_ativo_na_ponta()
    {
        foreach (var style in new[] { CursorStyle.MacOS, CursorStyle.T9 })
            foreach (var role in CursorRoles.All)
            {
                var info = CursorFile.Inspect(CursorArt.Create(style, role));
                Assert.NotNull(info);
                Assert.Equal(CursorArt.IsAnimated(role), info.Animated);
                Assert.True(info.LargestSize >= 96 && (!info.Animated || info.Frames > 10));
            }

        foreach (var style in Enum.GetValues<CursorStyle>().Skip(1))
            foreach (var role in CursorRoles.All)
            {
                var image = CursorArt.Render(style, role, 32);
                var solid = Enumerable.Range(0, 32 * 32).Where(i => image.Pixels[(i * 4) + 3] > 100).ToList();
                Assert.InRange(solid.Count, 20, 600);
                // O clique acontece junto do desenho, nunca longe dele.
                Assert.Contains(solid, i => Math.Abs((i % 32) - image.HotX) <= 3 && Math.Abs((i / 32) - image.HotY) <= 3 || role is CursorRole.Wait or CursorRole.SizeAll or CursorRole.No);
            }
    }

    [Fact]
    public void Arquivos_corrompidos_ou_maliciosos_sao_recusados()
    {
        var still = CursorArt.Create(CursorStyle.Dark, CursorRole.Arrow);
        var moving = CursorArt.Create(CursorStyle.Dark, CursorRole.Wait);
        Assert.Null(CursorFile.Inspect([]));
        Assert.Null(CursorFile.Inspect("MZ um programa com outra extensão"u8));
        Assert.Null(CursorFile.Inspect(still.AsSpan(0, still.Length / 2)));
        Assert.Null(CursorFile.Inspect(moving.AsSpan(0, moving.Length / 2)));
        Assert.Null(CursorFile.Inspect(Changed(still, 2, 1))); // Um ícone não é um cursor.
        Assert.Null(CursorFile.Inspect(Changed(still, 18, 0xFF, 0xFF, 0xFF, 0x7F))); // Imagem fora do arquivo.
        Assert.Null(CursorFile.Inspect(Changed(moving, 16, 0xFF, 0xFF, 0, 0))); // Cabeçalho maior que o real.
        Assert.Null(CursorFile.Inspect(Changed(moving, 24, 0xFF, 0xFF, 0, 0))); // Quadros que não existem.
        // Um segundo cabeçalho de animação.
        var second = moving.AsSpan(12, 44).ToArray();
        var twice = moving.AsSpan(0, 56).ToArray().Concat(second).Concat(moving.Skip(56)).ToArray();
        BitConverter.TryWriteBytes(twice.AsSpan(4), twice.Length - 8);
        Assert.Null(CursorFile.Inspect(twice));

        static byte[] Changed(byte[] file, int at, params byte[] bytes)
        {
            var copy = file.ToArray();
            bytes.CopyTo(copy, at);
            return copy;
        }
    }

    [Fact]
    public void Aplicar_trocar_e_restaurar_devolve_exatamente_o_que_havia()
    {
        var original = _system.State;
        _manager.Apply(new() { Style = CursorStyle.T9 });
        Assert.Equal(CursorCondition.Applied, _manager.Read().Condition);
        Assert.All(_system.State.Files.Values, f => Assert.True(File.Exists(f.Text)));
        Assert.Equal((48, 2, "T9Boost"), (_system.State.Pixels, _system.State.Size, _system.State.Scheme)); // Sem escolha, o tamanho do usuário fica.
        _manager.Apply(new() { Style = CursorStyle.Dark, Size = 4 });
        Assert.Equal((80, 4), (_system.State.Pixels, _system.State.Size));
        Assert.Single(_changes.Active());
        Assert.True(_manager.Restore());
        Assert.True(original.Matches(_system.State));
        Assert.Empty(_changes.Active());
        Assert.False(_manager.Restore());
    }

    [Fact]
    public void Falha_do_Windows_mantem_o_ponteiro_anterior_e_nao_registra_mudanca()
    {
        var original = _system.State;
        _system.Refuses = true;
        Assert.Throws<InvalidOperationException>(() => _manager.Apply(new() { Style = CursorStyle.Light }));
        Assert.True(original.Matches(_system.State));
        Assert.Empty(_changes.Active());
    }

    [Fact]
    public void Ponteiro_trocado_fora_do_T9Boost_vira_o_novo_original()
    {
        _manager.Apply(new() { Style = CursorStyle.T9 });
        var outside = new CursorState(new Dictionary<CursorRole, CursorValue> { [CursorRole.Arrow] = new(@"C:\outro.cur", false) }, "Outro", 1, 32, 1);
        _system.State = outside;
        Assert.Equal(CursorCondition.ChangedOutside, _manager.Read().Condition);
        _manager.Apply(new() { Style = CursorStyle.Dark });
        Assert.True(_manager.Restore());
        Assert.True(outside.Matches(_system.State));
    }

    [Fact]
    public void Sem_o_registro_da_mudanca_o_original_e_o_padrao_do_Windows()
    {
        _manager.Apply(new() { Style = CursorStyle.T9 });
        _changes.Forget(_changes.Active().Single().Id);
        _manager.Apply(new() { Style = CursorStyle.Dark });
        _manager.Restore();
        Assert.Equal(CursorManager.WindowsDefault(CursorRole.Arrow), _system.State.Files[CursorRole.Arrow]);
    }

    [Fact]
    public void Importar_confere_copia_e_usa_so_no_estado_escolhido()
    {
        var file = Path.Combine(_sandbox.Root, "Meu cursor.cur");
        File.WriteAllBytes(file, CursorArt.Create(CursorStyle.Light, CursorRole.Hand));
        var choice = _manager.Import(CursorRole.Hand, file);
        Assert.Equal("Meu cursor.cur", choice.Label);
        var settings = new CursorSettings { Style = CursorStyle.Windows }.With(CursorRole.Hand, choice).With(CursorRole.Wait, new(CursorRole.Wait, CursorStyle.T9, null, null));
        _manager.Apply(settings);
        Assert.StartsWith(Path.Combine(_directory, "Importados"), _system.State.Files[CursorRole.Hand].Text, StringComparison.Ordinal);
        Assert.EndsWith("Wait.ani", _system.State.Files[CursorRole.Wait].Text, StringComparison.Ordinal);
        Assert.Equal(CursorManager.WindowsDefault(CursorRole.Arrow), _system.State.Files[CursorRole.Arrow]);
        Assert.True(File.Exists(file));
        // Um nome com caminho nunca sai da pasta de importados.
        var outside = _manager.FileFor(settings.With(CursorRole.Arrow, new(CursorRole.Arrow, null, "../../fora.cur", null)), CursorRole.Arrow);
        Assert.Equal(Path.Combine(_directory, "Importados", "fora.cur"), outside.Text);

        File.WriteAllText(file, "nada a ver");
        Assert.Throws<InvalidOperationException>(() => _manager.Import(CursorRole.Hand, file));
    }

    [Theory]
    [InlineData("aero_arrow.cur", CursorRole.Arrow)]
    [InlineData("Normal Select.cur", CursorRole.Arrow)]
    [InlineData("Link Select.cur", CursorRole.Hand)]
    [InlineData("Text Select.cur", CursorRole.IBeam)]
    [InlineData("Working in Background.ani", CursorRole.AppStarting)]
    [InlineData("Busy.ani", CursorRole.Wait)]
    [InlineData("Diagonal Resize 1.cur", CursorRole.SizeNWSE)]
    [InlineData("SizeNESW.cur", CursorRole.SizeNESW)]
    [InlineData("Vertical Resize.cur", CursorRole.SizeNS)]
    [InlineData("Precision Select.cur", CursorRole.Crosshair)]
    [InlineData("Unavailable.cur", CursorRole.No)]
    [InlineData("Indisponível.cur", CursorRole.No)]
    [InlineData("Handwriting.cur", CursorRole.NWPen)]
    [InlineData("Alternate Select.cur", CursorRole.UpArrow)]
    [InlineData("xyz.cur", null)]
    [InlineData("novo.cur", null)]
    public void O_nome_do_arquivo_sugere_o_estado(string name, CursorRole? role) => Assert.Equal(role, CursorRoles.Guess(name));
}
