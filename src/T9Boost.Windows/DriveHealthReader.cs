using System.Globalization;
using System.Management;
using T9Boost.Core.Common;

namespace T9Boost.Windows;

/// <summary>Contadores de confiabilidade das unidades (SMART), pela API de armazenamento do Windows. Exige administrador.</summary>
public static class DriveHealthReader
{
    public static IReadOnlyList<DriveHealth> Read()
    {
        var result = new List<DriveHealth>();
        using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk");
        foreach (var item in searcher.Get().OfType<ManagementObject>())
            using (item)
            {
                try
                {
                    foreach (var counter in item.GetRelated("MSFT_StorageReliabilityCounter").OfType<ManagementObject>())
                        using (counter)
                        {
                            long? Value(string name) => counter[name] is { } v ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : null;
                            // Unidades que não informam um valor devolvem zero; zero grau ou zero hora não é leitura real.
                            result.Add(new(item["FriendlyName"]?.ToString()?.Trim() ?? "Unidade", item["SerialNumber"]?.ToString()?.Trim(), (int?)Value("Wear"),
                                Value("Temperature") is > 0 and var t ? (int)t : null, Value("PowerOnHours") is > 0 and var h ? h : null));
                        }
                }
                catch (ManagementException e)
                {
                    LocalLog.Warn($"SMART indisponível: {e.Message}");
                }
            }

        return result;
    }
}
