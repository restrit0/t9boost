using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using T9Boost.Core.Cs2;

namespace T9Boost.Windows.Cs2;

/// <summary>
/// Mede a rede de casa: o adaptador em uso, o tráfego total e a resposta do roteador. Nenhum endereço da internet é consultado e nenhum
/// pacote do jogo é lido.
/// </summary>
public static class NetworkProbe
{
    public static async Task<NetworkReport> ReadAsync(int requests, CancellationToken cancellation = default)
    {
        try
        {
            var active = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Adapter: n, Gateway: n.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any)))).FirstOrDefault(n => n.Gateway is not null);
            if (active.Gateway is null) return new();

            var clock = Stopwatch.StartNew();
            var before = active.Adapter.GetIPStatistics();
            var replies = new List<double?>();
            using (var ping = new Ping())
                for (var i = 0; i < requests; i++)
                {
                    var sent = Stopwatch.GetTimestamp();
                    PingReply? reply = null;
                    try
                    {
                        reply = await ping.SendPingAsync(active.Gateway, 1000).WaitAsync(cancellation).ConfigureAwait(false);
                    }
                    catch (PingException)
                    {
                        // Sem resposta: conta como perda, se as outras chegarem.
                    }

                    // O tempo do Windows vem em milissegundos inteiros; o relógio daqui distingue frações.
                    replies.Add(reply?.Status == IPStatus.Success ? Stopwatch.GetElapsedTime(sent).TotalMilliseconds : null);
                    await Task.Delay(100, cancellation).ConfigureAwait(false);
                }

            var after = active.Adapter.GetIPStatistics();
            return new NetworkReport
            {
                Adapter = active.Adapter.Description, IsWireless = active.Adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, LinkSpeed = active.Adapter.Speed > 0 ? active.Adapter.Speed : null,
                DownloadRate = Math.Max(0, 8 * (after.BytesReceived - before.BytesReceived) / clock.Elapsed.TotalSeconds), UploadRate = Math.Max(0, 8 * (after.BytesSent - before.BytesSent) / clock.Elapsed.TotalSeconds),
            }.WithReplies(replies);
        }
        catch (NetworkInformationException)
        {
            return new();
        }
    }
}
