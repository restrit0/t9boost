using System.Net;
using System.Runtime.CompilerServices;
using T9Boost.Windows.Cs2;

namespace T9Boost.Windows.Tests;

/// <summary>O que dá para provar sem uma placa NVIDIA: os formatos que o driver confere, a ausência dele e as leituras do Windows.</summary>
public class GpuBoostTests
{
    [Fact]
    public void Estruturas_tem_o_tamanho_que_o_cabecalho_da_nvidia_define()
    {
        Assert.Equal(4116, Unsafe.SizeOf<NvidiaLimiter.Profile>());
        Assert.Equal(12296, Unsafe.SizeOf<NvidiaLimiter.Application>());
        Assert.Equal(12320, Unsafe.SizeOf<NvidiaLimiter.Setting>());
    }

    [Fact]
    public void Sem_o_driver_da_nvidia_o_motivo_e_dito_e_nada_e_gravado()
    {
        var limiter = new NvidiaLimiter();
        if (File.Exists(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"))) return; // Com o driver, quem confere é "Testar neste PC".
        Assert.Contains("NVIDIA", limiter.Unavailable, StringComparison.Ordinal);
        Assert.Throws<Core.GpuBoost.LimiterException>(() => limiter.Read(@"C:\jogo\cs2.exe"));
        Assert.Throws<Core.GpuBoost.LimiterException>(() => limiter.Write(@"C:\jogo\cs2.exe", 100));
    }

    [Theory]
    [InlineData("192.168.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("172.40.0.1", false)]
    [InlineData("100.64.0.1", false)] // Rede do provedor.
    [InlineData("200.1.1.1", false)]
    public void Segundo_roteador_de_casa_nao_e_confundido_com_o_provedor(string address, bool isPrivate) => Assert.Equal(isPrivate, RouterProbe.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public async Task Roteador_que_nao_responde_conta_como_perda_sem_erro()
    {
        using var probe = new RouterProbe();
        var answered = false;
        for (var i = 0; i < 5; i++)
        {
            var reply = await probe.ReadAsync();
            Assert.True(reply.RouterMs is null or (>= 0 and < 2000));
            Assert.True(reply.ProviderMs is null or >= 0);
            if (reply.RouterLost) Assert.Null(reply.RouterMs);
            answered |= reply.RouterMs is not null;
            if (!answered) Assert.False(reply.RouterLost); // Quem nunca respondeu não perdeu pacotes.
        }
    }

    [Fact]
    public void Roteador_e_o_do_adaptador_que_leva_a_internet()
    {
        if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()) return;
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
        socket.Connect("192.0.2.1", 9); // Em UDP, só escolhe a rota: nada é enviado.
        var local = ((IPEndPoint)socket.LocalEndPoint!).Address;
        var route = RouterProbe.Route();
        Assert.NotNull(route);
        Assert.Contains(route.Value.Adapter.GetIPProperties().UnicastAddresses, a => a.Address.Equals(local));
        Assert.Equal(route.Value.Gateway, RouterProbe.Gateway());
    }

    [Fact]
    public async Task Carga_dos_drivers_vem_dos_contadores_do_windows()
    {
        using var probe = new DriverLoadProbe();
        await Task.Delay(1000);
        var load = probe.Read();
        Assert.NotNull(load);
        Assert.InRange(load.Value, 0, 100);
    }
}
