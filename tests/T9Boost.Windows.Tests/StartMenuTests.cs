using T9Boost.Core.StartMenu;
using T9Boost.Windows.StartMenu;

namespace T9Boost.Windows.Tests;

public sealed class StartMenuTests
{
    [Fact]
    public async Task Le_os_aplicativos_do_Windows_com_nome_e_imagem()
    {
        using var source = new StartApps();
        var apps = await source.ReadAsync();
        Assert.True(apps.Count > 5, $"{apps.Count} aplicativos");
        Assert.All(apps, a => Assert.False(string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Id)));
        Assert.Equal(apps.Count, apps.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var explorer = Assert.Single(apps, a => a.Id.Equals(StartCatalog.Explorer, StringComparison.OrdinalIgnoreCase));
        var picture = await source.PictureAsync(explorer.Id, 96);
        Assert.NotNull(picture);
        Assert.Equal(picture.Width * picture.Height * 4, picture.Pixels.Length);
        Assert.Contains(picture.Pixels, p => p != 0);
        Assert.Null(await source.PictureAsync("T9Boost.NaoExiste!App", 96));
    }

    /// <summary>Um programa antigo só tem o ícone de 32 pontos: o Windows o põe em uma moldura branca, e o menu não pode mostrá-la.</summary>
    [Fact]
    public async Task Um_icone_pequeno_vem_inteiro_sem_moldura_e_sem_contorno_claro()
    {
        const int size = 32;
        using var data = new MemoryStream();
        using (var w = new BinaryWriter(data, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            const int pixels = size * size * 4, mask = size * 4;
            foreach (var v in new short[] { 0, 1, 1 }) w.Write(v);
            w.Write([size, size, 0, 0]);
            foreach (var v in new short[] { 1, 32 }) w.Write(v);
            foreach (var v in new[] { 40 + pixels + mask, 22 }) w.Write(v);
            foreach (var v in new[] { 40, size, size * 2, 1 | (32 << 16), 0, pixels, 0, 0, 0, 0 }) w.Write(v);
            // Azul forte, com a borda meio transparente.
            for (var i = 0; i < size * size; i++) w.Write([(byte)245, (byte)97, (byte)85, (byte)(i % size is 0 or size - 1 || i / size is 0 or size - 1 ? 110 : 255)]);
            w.Write(new byte[mask]);
        }

        var file = Path.Combine(Path.GetTempPath(), $"t9boost-icone-{Guid.NewGuid():N}.ico");
        await File.WriteAllBytesAsync(file, data.ToArray());
        try
        {
            using var source = new StartApps();
            var picture = await source.PictureAsync(file, 96);
            Assert.NotNull(picture);
            Assert.False(IconPixels.Small(picture.Pixels, picture.Width, picture.Height) is not null);
            var shown = Enumerable.Range(0, picture.Width * picture.Height).Count(i => picture.Pixels[(i * 4) + 3] > 60);
            Assert.True(shown > picture.Width * picture.Height * 0.8, $"O ícone ocupa {shown} de {picture.Width}x{picture.Height}."); // Do tamanho dos outros.
            for (var i = 0; i < picture.Pixels.Length; i += 4) Assert.True(Math.Max(picture.Pixels[i], Math.Max(picture.Pixels[i + 1], picture.Pixels[i + 2])) <= picture.Pixels[i + 3], $"Ponto {i / 4} mais claro do que a opacidade dele.");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>O Roblox apaga a pasta da versão anterior e o atalho pode ficar nela: o menu mostrava a imagem de um programa qualquer.</summary>
    [Fact]
    public async Task Um_atalho_de_versao_apagada_usa_o_programa_da_versao_nova()
    {
        var root = Directory.CreateTempSubdirectory("t9boost-").FullName;
        try
        {
            var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");
            foreach (var folder in new[] { "version-2b", "version-3c", "outros" }) File.Copy(program, Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Versions", folder)).FullName, "Jogo.exe"));
            var newest = Path.Combine(root, "Versions", "version-3c", "Jogo.exe");
            File.SetLastWriteTimeUtc(Path.Combine(root, "Versions", "version-2b", "Jogo.exe"), DateTime.UtcNow.AddDays(-9));
            File.SetLastWriteTimeUtc(newest, DateTime.UtcNow.AddDays(-1));
            var app = new StartApp("T9Boost.NaoExiste!Jogo", "Jogo de teste", Path.Combine(root, "Versions", "version-1a", "Jogo.exe"));
            Assert.True(AppProgram.IsLost(app));
            Assert.Equal(newest, AppProgram.Newer(app.Target!));
            Assert.Null(AppProgram.Newer(Path.Combine(root, "Versions", "comum", "Jogo.exe"))); // Sem versão no nome, as pastas ao lado são de outros programas.

            using var source = new StartApps();
            var picture = await source.PictureAsync(app, 96);
            Assert.NotNull(picture);
            var expected = await source.PictureAsync(program, 96);
            Assert.True(IconPixels.IsSame(picture.Pixels, expected!.Pixels));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(PowerChoice.Restart, true, "/r /t 0")]
    [InlineData(PowerChoice.ShutDown, true, "/s /hybrid /t 0")]
    [InlineData(PowerChoice.ShutDown, false, "/s /t 0")]
    [InlineData(PowerChoice.SignOut, false, "/l")]
    public void Desligar_nunca_forca_o_fechamento_dos_programas(PowerChoice choice, bool startsFast, string expected)
    {
        var arguments = StartActions.Arguments(choice, startsFast);
        Assert.Equal(expected, arguments);
        Assert.DoesNotContain("/f", arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void So_abre_paginas_conhecidas_das_configuracoes() => Assert.False(StartActions.OpenSettings("ms-settings:nao-existe-na-lista"));
}
