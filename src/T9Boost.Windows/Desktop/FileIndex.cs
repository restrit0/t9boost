using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using T9Boost.Core.Common;
using T9Boost.Core.Search;

namespace T9Boost.Windows.Desktop;

public sealed record IndexedFile(string Path, string Name, bool IsFolder, DateTime? Changed);

/// <summary>
/// Pesquisa de arquivos no índice que o próprio Windows mantém. O T9Boost não cria outro índice. Use fora da linha da interface, uma
/// consulta por vez.
/// </summary>
public static class FileIndex
{
    private const string Source = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    /// <returns>Nulo quando a Pesquisa do Windows está desligada neste computador.</returns>
    public static IReadOnlyList<IndexedFile>? Find(string text, bool contents, int limit)
    {
        if (IndexQuery.Build(text, contents, limit) is not { } query) return [];
        object? connection = null, records = null;
        try
        {
            if (Type.GetTypeFromProgID("ADODB.Connection") is not { } connectionType || Type.GetTypeFromProgID("ADODB.Recordset") is not { } recordsType) return null;
            connection = Activator.CreateInstance(connectionType)!;
            Set(connection, "CommandTimeout", 5);
            Call(connection, "Open", Source);
            records = Activator.CreateInstance(recordsType)!;
            Call(records, "Open", query, connection);
            var found = new List<IndexedFile>();
            while (!(bool)Get(records, "EOF")!)
            {
                var row = (object[,])Call(records, "GetRows", 1)!;
                if (row[0, 0] is string path && Path.Exists(path)) found.Add(new(path, row[1, 0] as string ?? Path.GetFileName(path), row[2, 0] is "Directory", row[3, 0] as DateTime?));
            }

            return found;
        }
        catch (Exception e) when (e is COMException or TargetInvocationException or InvalidCastException or UnauthorizedAccessException)
        {
            LocalLog.Info($"Índice do Windows indisponível: {(e.InnerException ?? e).Message.Trim()}");
            return null;
        }
        finally
        {
            Close(records);
            Close(connection);
        }
    }

    private static void Close(object? target)
    {
        if (target is null) return;
        try
        {
            if ((int)Get(target, "State")! != 0) Call(target, "Close");
        }
        catch (Exception e) when (e is COMException or TargetInvocationException)
        {
            // Já estava fechado.
        }

        Marshal.FinalReleaseComObject(target);
    }

    private static object? Call(object target, string name, params object[] values) => target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, values, CultureInfo.InvariantCulture);
    private static object? Get(object target, string name) => target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null, CultureInfo.InvariantCulture);
    private static void Set(object target, string name, object value) => target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, [value], CultureInfo.InvariantCulture);
}
