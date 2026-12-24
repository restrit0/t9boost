using Microsoft.Win32;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Recovery;

namespace T9Boost.Windows;

/// <summary>
/// Impede que um programa abra com o Windows, do mesmo modo que o Gerenciador de Tarefas: o registro do programa não é alterado,
/// apenas a marca de "desativado". Só itens deste usuário; os demais são ajustados nas Configurações do Windows.
/// </summary>
public sealed class StartupManager(ChangeStore changes)
{
    private static readonly string[] Keys = ["Run", "StartupFolder"];

    public bool Disable(StartupEntry entry)
    {
        if (!entry.PerUser || !Keys.Contains(entry.ApprovalKey)) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SystemProbe.ApprovedKey + entry.ApprovalKey);
            var original = key.GetValue(entry.ValueName) as byte[];
            var disabled = new byte[12];
            disabled[0] = 3;
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(disabled, 4);
            var change = changes.Add(ChangeKind.Startup, entry.Name, $"{entry.ApprovalKey}|{entry.ValueName}", original is null ? "" : Convert.ToBase64String(original), Convert.ToBase64String(disabled));
            try
            {
                key.SetValue(entry.ValueName, disabled, RegistryValueKind.Binary);
                return true;
            }
            catch
            {
                changes.Forget(change.Id);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            LocalLog.Error($"Inicialização: {entry.Name}", e);
            return false;
        }
    }

    public bool Revert(SettingChange change)
    {
        if (change.Kind != ChangeKind.Startup || change.Target.Split('|', 2) is not [var approval, var value] || !Keys.Contains(approval)) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SystemProbe.ApprovedKey + approval);
            // Se o usuário já reativou pelo Windows, não há o que desfazer.
            if (key.GetValue(value) is byte[] { Length: > 0 } current && (current[0] & 1) != 0)
            {
                if (change.Original.Length == 0) key.DeleteValue(value, throwOnMissingValue: false);
                else key.SetValue(value, Convert.FromBase64String(change.Original), RegistryValueKind.Binary);
            }

            changes.MarkReverted(change.Id);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException)
        {
            LocalLog.Error($"Desfazer inicialização: {change.Name}", e);
            return false;
        }
    }
}
