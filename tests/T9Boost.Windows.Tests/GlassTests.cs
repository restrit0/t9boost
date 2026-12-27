using System.Net;
using Microsoft.Win32;
using T9Boost.Core.Glass;
using T9Boost.Windows.Glass;
using Xunit;

namespace T9Boost.Windows.Tests;

/// <summary>Arquivos e registro do Windows Glass, sem ligar nenhum efeito. O ciclo real roda em tests/glass.</summary>
public sealed class GlassTests : IDisposable
{
    private const string TestKey = @"SOFTWARE\T9BoostTeste";
    private readonly string _folder = Directory.CreateTempSubdirectory("t9glass").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        Registry.LocalMachine.DeleteSubKeyTree(TestKey, throwOnMissingSubKey: false);
    }

    [Fact]
    public void Modulo_em_arquivo_e_criado_atualizado_desligado_e_removido() => Cycle(new IniModuleStore(_folder));

    [Fact]
    public void Modulo_no_registro_e_criado_atualizado_desligado_e_removido()
    {
        var store = new RegistryModuleStore(_folder, TestKey);
        Cycle(store);
        store.Write(Plan(GlassPart.ContextMenus));
        using var settings = Registry.LocalMachine.OpenSubKey($@"{TestKey}\Mods\explorer-translucent-menus\Settings")!;
        Assert.Equal(70, settings.GetValue("materialsAndTint.tintOpacity")); // Números precisam ser DWORD para o motor lê-los.
        Assert.Equal("acrylic", settings.GetValue("materialsAndTint.backgroundEffect"));
    }

    [Fact]
    public void Modulo_reinstalado_pelo_usuario_deixa_de_ser_do_T9Boost()
    {
        var store = new IniModuleStore(_folder);
        store.Write(Plan(GlassPart.Taskbar));
        var file = Path.Combine(_folder, "Mods", GlassCatalog.Taskbar.Id + ".ini");
        File.WriteAllText(file, File.ReadAllText(file).Replace("_900001.dll", "_345678.dll", StringComparison.Ordinal), IniDocument.Encoding);
        Assert.True(store.Exists(GlassCatalog.Taskbar.Id));
        Assert.False(store.IsOurs(GlassCatalog.Taskbar.Id));
    }

    /// <summary>O motor lê o arquivo ao notar a mudança. Trocar ou apagar nesse instante era recusado pelo Windows.</summary>
    [Fact]
    public async Task Arquivo_em_leitura_pelo_motor_e_trocado_assim_que_liberado()
    {
        var store = new IniModuleStore(_folder);
        store.Write(Plan(GlassPart.Taskbar));
        var file = Path.Combine(_folder, "Mods", GlassCatalog.Taskbar.Id + ".ini");
        foreach (var action in new Action[] { () => store.Write(Plan(GlassPart.Taskbar), disabled: true), () => store.Delete(GlassCatalog.Taskbar.Id) })
        {
            Task pending;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                pending = Task.Run(action);
                await Task.Delay(500);
                Assert.False(pending.IsCompleted);
            }

            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(store.Exists(GlassCatalog.Taskbar.Id));
    }

    /// <summary>Um leitor que não solta o arquivo impede a troca, mas a configuração nova precisa chegar inteira, mesmo sendo menor.</summary>
    [Fact]
    public void Arquivo_preso_por_um_leitor_e_gravado_no_lugar()
    {
        var store = new IniModuleStore(_folder);
        store.Write(Plan(GlassPart.Taskbar));
        var file = Path.Combine(_folder, "Mods", GlassCatalog.Taskbar.Id + ".ini");
        File.AppendAllText(file, new string(';', 4000), IniDocument.Encoding);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) store.Write(Plan(GlassPart.Taskbar), disabled: true);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain(";;", text, StringComparison.Ordinal);
        Assert.Equal("1", IniDocument.Parse(text).Get("Mod", "Disabled"));
        Assert.False(File.Exists(file + ".novo"));
    }

    [Fact]
    public void Modulo_igual_nao_e_gravado_de_novo()
    {
        var store = new IniModuleStore(_folder);
        store.Write(Plan(GlassPart.Taskbar));
        var file = Path.Combine(_folder, "Mods", GlassCatalog.Taskbar.Id + ".ini");
        var before = File.ReadAllText(file);
        store.Write(Plan(GlassPart.Taskbar));
        Assert.Equal(before, File.ReadAllText(file));
        store.Write(Plan(GlassPart.Taskbar), disabled: true);
        Assert.NotEqual(IniDocument.Parse(before).Get("Mod", "SettingsChangeTime"), IniDocument.Parse(File.ReadAllText(file)).Get("Mod", "SettingsChangeTime"));
    }

    /// <summary>Quem segura um arquivo é identificado, e um processo comum nunca é encerrado por isso.</summary>
    [Fact]
    public void Processo_comum_com_o_arquivo_aberto_e_encontrado_e_continua_aberto()
    {
        var file = Path.Combine(_folder, "preso.ini");
        File.WriteAllText(file, "x");
        using var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Assert.Contains(Environment.ProcessId, FrozenPanels.Holders(file));
        Assert.False(FrozenPanels.Release(file));
    }

    [Fact]
    public void Windhawk_existente_e_lido_dos_arquivos_dele()
    {
        Assert.Null(WindhawkLocator.Read(_folder));
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.Combine(_folder, "windhawk.exe"));
        Directory.CreateDirectory(Path.Combine(_folder, @"Engine\1.7.3"));
        File.WriteAllText(Path.Combine(_folder, "windhawk.ini"), "[Storage]\r\nPortable=0\r\nCompilerPath=Compiler\r\nEnginePath=Engine\\1.7.3\r\n");
        var engine = Path.Combine(_folder, @"Engine\1.7.3\engine.ini");
        File.WriteAllText(engine, "[Storage]\r\nPortable=0\r\nAppDataPath=%ProgramData%\\Windhawk\\Engine\r\nRegistryKey=HKLM\\SOFTWARE\\Windhawk\\Engine\r\n", System.Text.Encoding.Unicode);
        var installed = WindhawkLocator.Read(_folder)!;
        Assert.False(installed.IsPortable);
        Assert.Equal(@"SOFTWARE\Windhawk\Engine", installed.RegistryKey);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Windhawk\Engine"), installed.EngineData);
        File.WriteAllText(engine, "[Storage]\r\nPortable=1\r\nAppDataPath=..\\..\\AppData\\Engine\r\n");
        var portable = WindhawkLocator.Read(_folder)!;
        Assert.True(portable.IsPortable);
        Assert.Equal(Path.Combine(_folder, @"AppData\Engine"), portable.EngineData);
        File.WriteAllText(engine, "[Storage]\r\nPortable=0\r\nAppDataPath=x\r\nRegistryKey=HKCU\\SOFTWARE\\X\r\n");
        Assert.Null(WindhawkLocator.Read(_folder)); // Só se escreve em HKLM do Windhawk oficial.
    }

    [Fact]
    public async Task Download_alterado_ou_grande_demais_e_descartado()
    {
        var target = Path.Combine(_folder, "x.dll");
        using var http = new HttpClient(new Fixed("conteúdo trocado"u8.ToArray()));
        var files = new GlassFiles(http);
        await Assert.ThrowsAsync<GlassException>(() => files.DownloadAsync(new("https://localhost/x"), new string('0', 64), target, 1000, default));
        await Assert.ThrowsAsync<GlassException>(() => files.DownloadAsync(new("https://localhost/x"), new string('0', 64), target, 5, default));
        Assert.Empty(Directory.GetFiles(_folder));
        await files.DownloadAsync(new("https://localhost/x"), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("conteúdo trocado"u8)), target, 1000, default);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Sem_internet_a_mensagem_e_clara_e_nada_fica_para_tras()
    {
        using var http = new HttpClient(new Fixed(null));
        var manager = new GlassManager(Path.Combine(_folder, "Glass"), http, new ElevatedRunner(_folder), null);
        var error = await Assert.ThrowsAsync<GlassException>(() => manager.PrepareAsync(null, default));
        Assert.Contains("internet", error.Message, StringComparison.Ordinal);
        Assert.False(manager.HasOwnComponents);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_folder, "Glass")));
    }

    [Fact]
    public void Assinatura_exige_arquivo_integro_e_o_autor_esperado()
    {
        var signed = Path.Combine(AppContext.BaseDirectory, "System.Management.dll");
        Assert.False(Signature.IsValid(signed, "Outro autor"));
        var changed = Path.Combine(_folder, "alterado.dll");
        var bytes = File.ReadAllBytes(signed);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(changed, bytes);
        Assert.False(Signature.IsValid(changed, "Microsoft Corporation"));
        Assert.True(Signature.IsValid(signed, ".NET") || Signature.IsValid(signed, "Microsoft Corporation"));
    }

    [Theory]
    [InlineData("GlassApply", "Light,dark,Taskbar", true)]
    [InlineData("GlassApply", "-", false)]
    [InlineData("GlassApply", "Light,dark,cmd.exe", false)]
    [InlineData("GlassApply", @"Light,dark,C:\x.dll", false)]
    [InlineData("GlassRemove", "-", true)]
    [InlineData("GlassRemove", "Taskbar", false)]
    [InlineData("RestorePoint", "-", true)]
    public void Operacoes_administrativas_aceitam_somente_valores_fechados(string operation, string values, bool accepted) =>
        Assert.Equal(accepted, ElevatedProtocol.Parse(["--operacao", operation, "--regras", values, "--simular", "False", "--canal", "T9Boost-" + new string('a', 32)]) is not null);

    private void Cycle(IGlassModuleStore store)
    {
        var id = GlassCatalog.Taskbar.Id;
        Assert.False(store.Exists(id));
        store.Write(Plan(GlassPart.Taskbar));
        Assert.True(store.Exists(id) && store.IsOurs(id));
        var first = Change(store);
        store.Write(GlassPlan.Build(GlassLevel.Intense, [GlassPart.Taskbar], dark: true).Single(p => p.Module == GlassCatalog.Taskbar)); // No mesmo segundo: o motor só relê se o número mudar.
        Assert.True(Change(store) > first);
        store.SetDisabled(id, true);
        Assert.True(store.IsOurs(id));
        store.Delete(id);
        Assert.False(store.Exists(id));
        store.Delete(id);
    }

    private long Change(IGlassModuleStore store)
    {
        if (store is IniModuleStore) return long.Parse(IniDocument.Parse(File.ReadAllText(Path.Combine(_folder, "Mods", GlassCatalog.Taskbar.Id + ".ini"))).Get("Mod", "SettingsChangeTime")!);
        using var key = Registry.LocalMachine.OpenSubKey($@"{TestKey}\Mods\{GlassCatalog.Taskbar.Id}")!;
        return Convert.ToInt64(key.GetValue("SettingsChangeTime"));
    }

    private static GlassModulePlan Plan(GlassPart part) => GlassPlan.Build(GlassLevel.Light, [part], dark: true).Single(p => p.Module == GlassCatalog.For(part));

    private sealed class Fixed(byte[]? content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            content is null ? throw new HttpRequestException("sem conexão") : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
    }
}
