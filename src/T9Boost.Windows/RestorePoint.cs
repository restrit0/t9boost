using System.Management;
using T9Boost.Core.Common;

namespace T9Boost.Windows;

public enum RestorePointResult
{
    Created,

    /// <summary>O Windows não cria um segundo ponto em menos de 24 horas.</summary>
    AlreadyRecent,

    /// <summary>A Proteção do Sistema está desligada ou recusou o pedido.</summary>
    Unavailable,
}

/// <summary>Ponto de restauração pela classe documentada SystemRestore. Exige administrador.</summary>
public static class RestorePoint
{
    public static RestorePointResult Create(string description)
    {
        try
        {
            var before = Latest();
            using var restore = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
            using var parameters = restore.GetMethodParameters("CreateRestorePoint");
            (parameters["Description"], parameters["RestorePointType"], parameters["EventType"]) = (description, 12, 100); // MODIFY_SETTINGS, BEGIN_SYSTEM_CHANGE
            using var result = restore.InvokeMethod("CreateRestorePoint", parameters, null);
            if (Convert.ToInt32(result["ReturnValue"]) != 0) return RestorePointResult.Unavailable;
            var after = Latest();
            // O Windows responde "sucesso" mesmo quando decide não criar: só a lista diz a verdade.
            return after?.Sequence > (before?.Sequence ?? 0) ? RestorePointResult.Created
                : after is { } last && DateTime.UtcNow - last.Created < TimeSpan.FromHours(24) ? RestorePointResult.AlreadyRecent : RestorePointResult.Unavailable;
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            LocalLog.Error("Ponto de restauração.", e);
            return RestorePointResult.Unavailable;
        }
    }

    private static (uint Sequence, DateTime Created)? Latest()
    {
        using var searcher = new ManagementObjectSearcher(@"\\.\root\default", "SELECT SequenceNumber, CreationTime FROM SystemRestore");
        using var points = searcher.Get();
        (uint Sequence, DateTime Created)? latest = null;
        foreach (var item in points)
            using (item)
            {
                var sequence = Convert.ToUInt32(item["SequenceNumber"]);
                if (latest is null || sequence > latest.Value.Sequence) latest = (sequence, ManagementDateTimeConverter.ToDateTime((string)item["CreationTime"]).ToUniversalTime());
            }

        return latest;
    }
}
