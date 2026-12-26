using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Common;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Cs2;

public enum Cs2Target
{
    /// <summary>Opções gráficas do jogo, em cs2_video.txt.</summary>
    Video,

    /// <summary>Preferências do jogo, como o limite de FPS.</summary>
    Convars,

    /// <summary>Opções do Windows que valem só para este usuário.</summary>
    Windows,

    /// <summary>O que o próprio T9Boost faz enquanto o jogo está aberto.</summary>
    Session,
}

/// <summary>Uma mudança com o valor de antes. Vazio em <paramref name="From"/> significa que o valor não existia.</summary>
public sealed record SettingEdit(Cs2Target Target, string Key, string From, string To)
{
    public SettingEdit Reversed => this with { From = To, To = From };
    public bool NeedsGameClosed => Target is Cs2Target.Video or Cs2Target.Convars;
}

/// <summary>Lugar onde um grupo de configurações é lido e gravado. As falhas são <see cref="InvalidOperationException"/> com o texto pronto.</summary>
public interface ICs2Target
{
    /// <returns>Nulo quando a configuração não existe neste computador ou nesta versão do jogo; vazio quando pode existir e não foi definida.</returns>
    string? Read(string key);

    /// <summary>Grava todos os valores de uma vez, ou nenhum.</summary>
    void Write(IReadOnlyDictionary<string, string> values);
}

/// <param name="Kept">Configurações que mudaram depois, por você ou pelo jogo, e por isso não foram sobrescritas.</param>
public sealed record RevertResult(int Restored, IReadOnlyList<SettingEdit> Kept);

[JsonSerializable(typeof(IReadOnlyList<SettingEdit>))]
[JsonSourceGenerationOptions(UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
internal sealed partial class SettingEditJson : JsonSerializerContext;

/// <summary>
/// Aplica e desfaz ajustes do CS2 Boost. O valor original é registrado antes, cada gravação é lida de volta e uma falha no meio desfaz o
/// que já tinha sido gravado. Um valor que o usuário mudou depois nunca é sobrescrito em silêncio.
/// </summary>
public sealed class Cs2SettingsManager(IReadOnlyDictionary<Cs2Target, ICs2Target> targets, ChangeStore changes)
{
    private readonly Lock _gate = new();

    public event Action? Changed;

    public string? Read(Cs2Target target, string key) => targets.TryGetValue(target, out var place) ? place.Read(key) : null;

    /// <summary>Ajustes em vigor, do mais novo ao mais antigo.</summary>
    public IReadOnlyList<SettingChange> Active() => [.. changes.Active().Where(c => c.Kind == ChangeKind.Cs2)];

    /// <returns>Nulo quando tudo já estava com o valor pedido: nada é gravado nem registrado.</returns>
    public SettingChange? Apply(string name, IEnumerable<SettingEdit> wanted)
    {
        SettingChange? change;
        lock (_gate)
        {
            List<SettingEdit> edits = [];
            foreach (var edit in wanted)
            {
                var now = Read(edit.Target, edit.Key) ?? throw new InvalidOperationException($"{NameOf(edit)} não existe nesta versão do jogo ou do Windows. Nada foi alterado.");
                if (VideoOptions.Find(edit.Key)?.Accepts(edit.To) == false) throw new InvalidOperationException($"{NameOf(edit)} não aceita o valor {edit.To}. Nada foi alterado.");
                if (!SameValue(now, edit.To)) edits.Add(edit with { From = now });
            }

            if (edits.Count == 0) return null;
            change = changes.Add(ChangeKind.Cs2, name, string.Join(", ", edits.Select(NameOf).Distinct()), Serialize(edits), Serialize(edits.Select(e => e.Reversed)));
            var written = new List<IGrouping<Cs2Target, SettingEdit>>();
            try
            {
                foreach (var group in edits.GroupBy(e => e.Target))
                {
                    written.Add(group);
                    targets[group.Key].Write(group.ToDictionary(e => e.Key, e => e.To));
                    if (group.FirstOrDefault(e => !SameValue(Read(e.Target, e.Key), e.To)) is { } wrong) throw new InvalidOperationException($"{NameOf(wrong)} não ficou com o valor pedido.");
                }
            }
            catch (InvalidOperationException e)
            {
                var clean = true;
                foreach (var group in written) clean &= TryRestore(group);
                // Com a volta incompleta, o registro continua no T9Recovery para uma nova tentativa.
                if (clean) changes.Forget(change.Id);
                throw new InvalidOperationException(clean ? $"{e.Message} Tudo voltou ao que era." : $"{e.Message} Parte das mudanças não pôde ser desfeita agora: tente de novo no T9Recovery.", e);
            }
        }

        Changed?.Invoke();
        return change;
    }

    public RevertResult Revert(SettingChange change)
    {
        RevertResult result;
        lock (_gate)
        {
            // Um ajuste mais novo sobre a mesma configuração passa a guardar o original mais antigo: nenhum dos dois perde o caminho de volta.
            var newer = Active().TakeWhile(c => c.Id != change.Id).Reverse().Select(c => (Change: c, Edits: Edits(c).ToList())).ToList();
            List<SettingEdit> restore = [], kept = [];
            foreach (var edit in Edits(change))
            {
                var holder = newer.FindIndex(n => n.Edits.Exists(e => Same(e, edit)));
                if (holder >= 0)
                {
                    var (owner, edits) = newer[holder];
                    edits[edits.FindIndex(e => Same(e, edit))] = edits.First(e => Same(e, edit)) with { From = edit.From };
                    changes.SetOriginal(owner.Id, Serialize(edits));
                    continue;
                }

                var now = Read(edit.Target, edit.Key);
                if (SameValue(now, edit.To)) restore.Add(edit);
                else if (!SameValue(now, edit.From)) kept.Add(edit);
            }

            foreach (var group in restore.GroupBy(e => e.Target)) targets[group.Key].Write(group.ToDictionary(e => e.Key, e => e.From));
            if (restore.FirstOrDefault(e => !SameValue(Read(e.Target, e.Key), e.From)) is { } wrong) throw new InvalidOperationException($"{NameOf(wrong)} não voltou ao valor original.");
            changes.MarkReverted(change.Id);
            result = new(restore.Count, kept);
        }

        Changed?.Invoke();
        return result;
    }

    public void Rename(SettingChange change, string name)
    {
        changes.Rename(change.Id, name);
        Changed?.Invoke();
    }

    /// <summary>Troca um ajuste conjunto por um registro para cada configuração, para que cada uma possa ser desfeita sozinha.</summary>
    public void Split(SettingChange change)
    {
        lock (_gate)
        {
            // Primeiro os novos: se o T9Boost fechar no meio, sobra um registro repetido, e nunca uma mudança sem caminho de volta.
            foreach (var edit in Edits(change)) changes.Add(ChangeKind.Cs2, NameOf(edit), NameOf(edit), Serialize([edit]), Serialize([edit.Reversed]));
            changes.Forget(change.Id);
        }

        Changed?.Invoke();
    }

    /// <summary>Do mais novo ao mais antigo, até o estado de antes do primeiro ajuste.</summary>
    public RevertResult RevertAll()
    {
        var results = Active().Select(Revert).ToList();
        return new(results.Sum(r => r.Restored), [.. results.SelectMany(r => r.Kept).DistinctBy(e => (e.Target, e.Key))]);
    }

    public static IReadOnlyList<SettingEdit> Edits(SettingChange change)
    {
        try
        {
            return JsonSerializer.Deserialize(change.Original, SettingEditJson.Default.IReadOnlyListSettingEdit) ?? [];
        }
        catch (JsonException e)
        {
            LocalLog.Error("Registro do CS2 Boost ilegível.", e);
            return [];
        }
    }

    public static string NameOf(SettingEdit edit) => VideoOptions.Find(edit.Key)?.Name ?? edit.Key switch
    {
        SettingKeys.FpsLimit => "Limite de FPS", SettingKeys.GameMode => "Modo de Jogo do Windows", SettingKeys.Recording => "Gravação em segundo plano", SettingKeys.GamingPower => "Energia durante o jogo",
        SettingKeys.Background => "Programas em segundo plano", _ => edit.Key,
    };

    public static string LabelOf(SettingEdit edit, string value) => VideoOptions.Find(edit.Key)?.LabelOf(value) ?? edit.Key switch
    {
        SettingKeys.FpsLimit => value is "0" ? "Sem limite" : $"{value} FPS", _ => value switch { "1" => "Ligado", "0" => "Desligado", "" => "Padrão", _ => value },
    };

    /// <summary>O jogo pode regravar 300 como 300.000000: é o mesmo valor.</summary>
    public static bool SameValue(string? a, string? b) => a == b
        || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && x.Equals(y);

    private static bool Same(SettingEdit a, SettingEdit b) => a.Target == b.Target && a.Key.Equals(b.Key, StringComparison.OrdinalIgnoreCase);

    private static string Serialize(IEnumerable<SettingEdit> edits) => JsonSerializer.Serialize([.. edits], SettingEditJson.Default.IReadOnlyListSettingEdit);

    private bool TryRestore(IGrouping<Cs2Target, SettingEdit> group)
    {
        try
        {
            var pending = group.Where(e => !SameValue(Read(e.Target, e.Key), e.From)).ToDictionary(e => e.Key, e => e.From);
            if (pending.Count > 0) targets[group.Key].Write(pending);
            return group.All(e => SameValue(Read(e.Target, e.Key), e.From));
        }
        catch (InvalidOperationException e)
        {
            LocalLog.Error("Volta de um ajuste do CS2 Boost.", e);
            return false;
        }
    }
}

public static class SettingKeys
{
    public const string FpsLimit = "fps_max", GameMode = "GameMode", Recording = "Recording", GamingPower = "GamingPower", Background = "Background";
}

/// <summary>
/// Um arquivo de configuração do jogo. Só é gravado com o jogo fechado, depois de uma cópia de segurança, e a troca é feita de uma vez:
/// uma queda de energia deixa o arquivo antigo ou o novo, nunca a metade.
/// </summary>
/// <param name="file">Caminho atual; nulo quando o jogo ainda não criou o arquivo.</param>
/// <param name="isRunning">Diz se o jogo está aberto agora.</param>
public sealed class ValveFileTarget(Func<string?> file, Func<bool> isRunning, string backups) : ICs2Target
{
    private const int KeptBackups = 20;

    public string? Read(string key) => Open()?.Document[key];

    public void Write(IReadOnlyDictionary<string, string> values)
    {
        if (isRunning()) throw new InvalidOperationException("Feche o Counter-Strike 2 antes: ele regrava as configurações ao sair.");
        var (path, bytes, document) = Open() ?? throw new InvalidOperationException("O arquivo de configurações do jogo não foi encontrado ou está em um formato que o T9Boost não conhece.");
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)) throw new InvalidOperationException("O arquivo de configurações está marcado como somente leitura. Desmarque nas propriedades dele se quiser que o T9Boost o altere.");
        foreach (var (key, value) in values)
            if (!document.Set(key, value)) throw new InvalidOperationException($"O valor {value} de {key} não é aceito por esta versão do jogo.");
        var pending = path + ".t9boost";
        try
        {
            Backup(path, bytes);
            using (var stream = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) stream.Write(document.ToBytes());
            // O jogo pode ter sido aberto, ou o arquivo alterado, enquanto a cópia era feita.
            if (isRunning() || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) throw new InvalidOperationException("O arquivo mudou durante a gravação. Nada foi alterado.");
            File.Replace(pending, path, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"O arquivo de configurações não pôde ser gravado: {e.Message}", e);
        }
        finally
        {
            Quietly(() => File.Delete(pending));
        }
    }

    private (string Path, byte[] Bytes, ValveDocument Document)? Open()
    {
        try
        {
            return file() is { } path && File.Exists(path) && File.ReadAllBytes(path) is var bytes && ValveDocument.Parse(bytes) is { } document ? (path, bytes, document) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Warn($"Configuração do CS2 ilegível: {e.Message}");
            return null;
        }
    }

    private void Backup(string path, byte[] bytes)
    {
        Directory.CreateDirectory(backups);
        var name = Path.GetFileNameWithoutExtension(path);
        File.WriteAllBytes(Path.Combine(backups, $"{name} {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}{Path.GetExtension(path)}"), bytes);
        // A primeira cópia é o arquivo de antes do T9Boost e nunca é removida.
        foreach (var old in Directory.GetFiles(backups, name + " *").Order(StringComparer.Ordinal).Skip(1).SkipLast(KeptBackups - 1)) Quietly(() => File.Delete(old));
    }

    private static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sobra inofensiva: a próxima gravação usa o mesmo nome.
        }
    }
}
