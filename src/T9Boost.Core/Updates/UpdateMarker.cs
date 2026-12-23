using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Common;

namespace T9Boost.Core.Updates;

public sealed record PendingUpdate(string From, string To, int FailedStarts = 0);

[JsonSerializable(typeof(PendingUpdate))]
internal sealed partial class PendingUpdateJson : JsonSerializerContext;

/// <summary>
/// Acompanha a primeira abertura após uma atualização. Se a nova versão não conseguir abrir duas vezes,
/// o T9Boost oferece a reinstalação da versão anterior antes mesmo de carregar a interface.
/// </summary>
public sealed class UpdateMarker(string updatesDirectory)
{
    private const int FailedStartsBeforeRollback = 2;
    private readonly string _file = Path.Combine(updatesDirectory, "pending.json");

    public void Write(PendingUpdate update)
    {
        Directory.CreateDirectory(updatesDirectory);
        File.WriteAllText(_file, JsonSerializer.Serialize(update, PendingUpdateJson.Default.PendingUpdate));
    }

    public PendingUpdate? Read()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize(File.ReadAllText(_file), PendingUpdateJson.Default.PendingUpdate) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Chamado no início da execução. Retorna a atualização que deve ser revertida, se for o caso.</summary>
    public PendingUpdate? RegisterStart(SemVersion running)
    {
        if (Read() is not { } pending || pending.To != running.ToString()) return null;
        if (pending.FailedStarts >= FailedStartsBeforeRollback) return pending;
        Write(pending with { FailedStarts = pending.FailedStarts + 1 });
        return null;
    }

    /// <summary>Chamado quando a janela principal está utilizável. Informa a versão recém-instalada, na primeira vez.</summary>
    public PendingUpdate? ConfirmHealthy(SemVersion running)
    {
        if (Read() is not { } pending || pending.To != running.ToString()) return null;
        Clear();
        return pending;
    }

    public void Clear()
    {
        try
        {
            File.Delete(_file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Warn("Marcador de atualização não pôde ser removido.");
        }
    }
}
