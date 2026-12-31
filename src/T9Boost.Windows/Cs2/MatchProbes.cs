using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace T9Boost.Windows.Cs2;

public readonly record struct RouterReply(double? RouterMs, bool RouterLost, double? ProviderMs);

/// <summary>
/// Durante a partida, um pedido pequeno ao roteador e outro ao primeiro equipamento do provedor. O segundo leva um endereço reservado para
/// documentação e é descartado de propósito logo depois do roteador: nenhum serviço da internet é contatado e nada do computador é enviado.
/// </summary>
public sealed class RouterProbe : IDisposable
{
    private const int Timeout = 1000, FarthestHop = 5, Refresh = 30, Attempts = 3;

    /// <summary>TEST-NET-1, da RFC 5737: não pertence a ninguém.</summary>
    private static readonly IPAddress Nowhere = new([192, 0, 2, 1]);

    private readonly Ping _router = new(), _provider = new();
    private IPAddress? _gateway;
    private int _reads, _hop, _attempts;

    public async Task<RouterReply> ReadAsync(CancellationToken cancellation = default)
    {
        if (_reads++ % Refresh == 0 && Gateway() is var now && !Equals(now, _gateway)) (_gateway, _hop, _attempts) = (now, 0, 0);
        if (_gateway is not { } gateway) return default;
        if (_hop == 0 && _attempts < Attempts && _reads % Refresh == 1)
        {
            _attempts++;
            for (var hop = 2; hop <= FarthestHop && _hop == 0; hop++)
                if (await SendAsync(_provider, Nowhere, hop, cancellation).ConfigureAwait(false) is { Address: { } address } && !address.Equals(gateway) && !IsPrivate(address)) _hop = hop;
        }

        var router = SendAsync(_router, gateway, 64, cancellation);
        var provider = _hop > 0 ? SendAsync(_provider, Nowhere, _hop, cancellation) : null;
        var reply = await router.ConfigureAwait(false);
        return new(reply?.Milliseconds, reply is null, provider is null ? null : (await provider.ConfigureAwait(false))?.Milliseconds);
    }

    internal static IPAddress? Gateway()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <summary>Endereços de rede de casa: um segundo roteador ainda não é o provedor.</summary>
    internal static bool IsPrivate(IPAddress address) => address.GetAddressBytes() is [10, ..] or [172, >= 16 and < 32, ..] or [192, 168, ..] or [169, 254, ..] or { Length: not 4 };

    private static async Task<(IPAddress Address, double Milliseconds)?> SendAsync(Ping ping, IPAddress address, int hops, CancellationToken cancellation)
    {
        var sent = Stopwatch.GetTimestamp();
        try
        {
            var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(Timeout), new byte[16], new(hops, dontFragment: false), cancellation).ConfigureAwait(false);
            // O tempo do Windows vem em milissegundos inteiros; o relógio daqui distingue frações.
            return reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded ? (reply.Address, Stopwatch.GetElapsedTime(sent).TotalMilliseconds) : null;
        }
        catch (PingException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _router.Dispose();
        _provider.Dispose();
    }
}

/// <summary>
/// Tempo que os drivers tomam de cada núcleo em interrupções e DPCs, pelos contadores do Windows. É tempo ocupado, e não a duração de cada
/// uma, que só uma captura do núcleo do sistema, como administrador, mostraria.
/// </summary>
public sealed class DriverLoadProbe : IDisposable
{
    private readonly List<(nint Dpc, nint Interrupt)> _cores = [];
    private nint _query;

    public DriverLoadProbe()
    {
        if (Native.PdhOpenQuery(0, 0, out _query) != 0)
        {
            _query = 0;
            return;
        }

        for (var core = 0; core < Math.Min(Environment.ProcessorCount, 64); core++)
            if (Native.PdhAddEnglishCounter(_query, $@"\Processor Information(0,{core})\% DPC Time", 0, out var dpc) == 0 && Native.PdhAddEnglishCounter(_query, $@"\Processor Information(0,{core})\% Interrupt Time", 0, out var interrupt) == 0)
                _cores.Add((dpc, interrupt));
        _ = Native.PdhCollectQueryData(_query); // Contadores de taxa precisam de uma leitura inicial.
    }

    /// <summary>O núcleo mais ocupado por drivers desde a leitura anterior, em porcentagem.</summary>
    public double? Read()
    {
        if (_query == 0 || Native.PdhCollectQueryData(_query) != 0) return null;
        return _cores.Max(c => LiveMonitor.Counter(c.Dpc) + LiveMonitor.Counter(c.Interrupt)) is { } busiest ? Math.Clamp(busiest, 0, 100) : null;
    }

    public void Dispose()
    {
        if (_query != 0) _ = Native.PdhCloseQuery(_query);
        _query = 0;
    }
}
