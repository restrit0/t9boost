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
