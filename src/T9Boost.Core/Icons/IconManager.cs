using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Icons;

/// <param name="Expand">Texto com variáveis, como %SystemRoot%. O tipo é preservado na restauração.</param>
public sealed record IconValue(string Text, bool Expand = false);

/// <summary>Os ícones do Windows do usuário atual. As falhas são <see cref="InvalidOperationException"/> com o texto pronto para o usuário.</summary>
public interface IIconSystem
{
    IconValue? Read(IconSlot slot);

    /// <summary>Nulo apaga o valor e as chaves que ficarem vazias.</summary>
    void Write(IconSlot slot, IconValue? value);
    IReadOnlyList<(char Letter, DriveKind Kind)> Drives();

    /// <summary>Tipo do Windows em que a extensão abre, ou nulo quando ela é de outro programa.</summary>
    string? TypeOf(string extension);

    /// <summary>Números, dentro de explorer.exe, do ícone que o Explorador mostra na barra de tarefas. Vazio quando não dá para saber.</summary>
    IReadOnlyList<int> ExplorerIcons();

    /// <summary>Pede ao Windows que redesenhe os ícones agora.</summary>
    void Refresh();
}

public enum IconCondition
{
    Original,
    Applied,

    /// <summary>Outro programa trocou parte dos ícones depois do T9Boost.</summary>
    ChangedOutside,
}

/// <summary>
/// Troca e devolve os ícones do Windows pelos valores do registro do próprio usuário. Nada fica em execução: depois de aplicado, é o Windows
/// que lê os arquivos, inclusive ao reiniciar. Nenhum arquivo do Windows é tocado, e o valor de antes é gravado antes de cada mudança.
/// </summary>
/// <param name="open">Abre um desenho que vem com o T9Boost.</param>
/// <param name="libraries">Onde ficam as bibliotecas com o desenho das pastas comuns e do Explorador, usadas pelo Windows Glass.</param>
public sealed class IconManager(IIconSystem system, ChangeStore changes, string directory, Func<string, Stream> open, string? libraries = null)
{
    private const string Target = "Ícones do Windows deste usuário";
    private readonly Lock _gate = new();

    private sealed record Entry(string Key, string Name, IconValue? Value)
    {
        public IconSlot Slot => new(Key, Name);
    }

    public string FileFor(string icon) => Path.Combine(directory, IconCatalog.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), icon + ".ico");

    public IconCondition Read()
    {
        if (Recorded() is not { } change || Parse(change.Applied) is not { } applied) return IconCondition.Original;
        return applied.All(e => Holds(e.Slot, e.Value, system.Read(e.Slot))) ? IconCondition.Applied : IconCondition.ChangedOutside;
    }

    /// <summary>Troca todos de uma vez. Se o Windows não confirmar, tudo volta ao que era.</summary>
    public void Apply()
    {
        lock (_gate) Put();
    }

    /// <summary>Inclui o que apareceu depois da troca: uma unidade nova, um tipo de arquivo que passou a ser do Windows ou desenhos novos.</summary>
    /// <returns>Falso quando os ícones não estão trocados ou nada mudou.</returns>
    public bool Extend()
    {
        lock (_gate)
        {
            if (Recorded() is not { } change || Parse(change.Applied) is not { } applied) return false;
            var known = applied.ToDictionary(e => e.Slot, e => e.Value);
            var current = Path.GetDirectoryName(FileFor("pasta"))!;
            // O que outro programa trocou é uma escolha mais nova: só entra o que falta, e o que é nosso de uma revisão anterior.
            var missing = Slots().Where(s => !known.TryGetValue(s.Key, out var value) || (value?.Text.StartsWith(current, StringComparison.OrdinalIgnoreCase) == false && IsOurs(system.Read(s.Key)))).Select(s => s.Key).ToHashSet();
            if (missing.Count == 0) return false;
            Put(missing);
            return true;
        }
    }

    /// <summary>Uma versão nova do T9Boost pode trazer uma biblioteca que a anterior não tinha.</summary>
    /// <returns>Verdadeiro quando, com os ícones já trocados, há um desenho novo que o Explorador ainda não mostrou.</returns>
    public bool RenewLibraries()
    {
        lock (_gate) return Recorded() is not null && BuildLibraries();
    }

    /// <returns>Falso quando não havia nada a desfazer.</returns>
    public bool Restore()
    {
        lock (_gate)
        {
            if (Recorded() is not { } change) return false;
            var original = Parse(change.Original) ?? throw new InvalidOperationException("O registro dos ícones originais está ilegível.");
            Return(original);
            if (original.Any(e => IsOurs(system.Read(e.Slot)))) throw new InvalidOperationException("O Windows não confirmou a restauração de todos os ícones. Tente de novo.");
            changes.MarkReverted(change.Id);
            return true;
        }
    }

    private void Put(HashSet<IconSlot>? only = null)
    {
        var slots = Slots().Where(s => only?.Contains(s.Key) != false).ToDictionary();
        foreach (var icon in slots.Values.Append(IconCatalog.TrashFull).Distinct()) Extract(icon);
        BuildLibraries();
        var before = slots.Keys.ToDictionary(s => s, system.Read);
        var recorded = Recorded();
        var first = recorded is null ? [] : (Parse(recorded.Original) ?? []).ToDictionary(e => e.Slot, e => e.Value);
        // O original é o de antes da primeira troca. Um valor mudado fora daqui passa a ser essa escolha mais nova; o nosso nunca é o original.
        foreach (var (slot, value) in before)
            if (!first.ContainsKey(slot) || !IsOurs(value)) first[slot] = IsOurs(value) ? null : value;
        var wanted = slots.ToDictionary(s => s.Key, s => Value(IconCatalog.IsTrashState(s.Key) && IsFull(s.Key, before) ? IconCatalog.TrashFull : s.Value));
        var applied = (recorded is null ? [] : Parse(recorded.Applied) ?? []).ToDictionary(e => e.Slot, e => e.Value);
        foreach (var (slot, value) in wanted) applied[slot] = value;

        var change = changes.Add(ChangeKind.Icons, "Ícones estilo macOS", Target, Format(first), Format(applied));
        try
        {
            foreach (var (slot, value) in wanted) system.Write(slot, value);
        }
        catch (InvalidOperationException)
        {
            GiveUp();
            throw;
        }

        if (wanted.Any(w => !Holds(w.Key, w.Value, system.Read(w.Key))))
        {
            GiveUp();
            throw new InvalidOperationException("O Windows não confirmou a troca. Os ícones de antes foram mantidos.");
        }

        if (recorded is not null) changes.Forget(recorded.Id);
        system.Refresh();

        void GiveUp()
        {
            foreach (var (slot, value) in before) system.Write(slot, value);
            changes.Forget(change.Id);
            system.Refresh();
        }
    }

    /// <summary>Só volta o que ainda é do T9Boost: um ícone trocado por outro programa depois disso é uma escolha mais nova.</summary>
    private void Return(List<Entry> original)
    {
        foreach (var entry in original)
        {
            var current = system.Read(entry.Slot);
            if (!IsOurs(current)) continue;
            var value = entry.Value;
            if (IconCatalog.IsTrashState(entry.Slot) && value is not null) value = original.FirstOrDefault(e => e.Key == entry.Key && e.Name == (current == Value(IconCatalog.TrashFull) ? "full" : "empty"))?.Value ?? value;
            system.Write(entry.Slot, value);
        }

        system.Refresh();
    }

    private IReadOnlyDictionary<IconSlot, string> Slots() => IconCatalog.Slots(system.Drives(), system.TypeOf);
    private IconValue Value(string icon) => new($"{FileFor(icon)},0");
    private bool IsOurs(IconValue? value) => value?.Text.StartsWith(directory, StringComparison.OrdinalIgnoreCase) == true;
    private static bool IsFull(IconSlot slot, Dictionary<IconSlot, IconValue?> values) => values[slot] is { } now && now == values.GetValueOrDefault(slot with { Name = "full" }) && now != values.GetValueOrDefault(slot with { Name = "empty" });
    private bool Holds(IconSlot slot, IconValue? wanted, IconValue? current) => current == wanted || (IconCatalog.IsTrashState(slot) && (current == Value(IconCatalog.TrashEmpty) || current == Value(IconCatalog.TrashFull)));

    private void Extract(string icon)
    {
        var path = FileFor(icon);
        if (File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = $"{path}.{Guid.NewGuid():N}";
        using (var source = open(icon))
        using (var target = File.Create(pending)) source.CopyTo(target);
        File.Move(pending, path, overwrite: true); // Um arquivo pela metade nunca recebe o nome definitivo.
    }

    private bool BuildLibraries()
    {
        if (libraries is null) return false;
        var folders = Build(IconCatalog.FolderLibrary, IconCatalog.FolderResources);
        return Build(IconCatalog.ExplorerLibrary, [.. system.ExplorerIcons().Select(n => (n, IconCatalog.ExplorerIcon))]) || folders;

        bool Build(string name, IReadOnlyList<(int Number, string Icon)> icons)
        {
            if (icons.Count == 0) return false;
            var library = Path.Combine(libraries, name);
            var content = IconLibrary.Build(icons.ToDictionary(f => f.Number, f => Read(f.Icon)));
            if (File.Exists(library) && File.ReadAllBytes(library).AsSpan().SequenceEqual(content)) return false;
            Directory.CreateDirectory(libraries);
            var pending = $"{library}.{Guid.NewGuid():N}";
            File.WriteAllBytes(pending, content);
            File.Move(pending, library, overwrite: true);
            return true;
        }

        byte[] Read(string icon)
        {
            using var source = open(icon);
            using var copy = new MemoryStream();
            source.CopyTo(copy);
            return copy.ToArray();
        }
    }

    private SettingChange? Recorded() => changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Icons);
    private static string Format(Dictionary<IconSlot, IconValue?> values) => JsonSerializer.Serialize(values.Select(v => new Entry(v.Key.Key, v.Key.Name, v.Value)));

    private static List<Entry>? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<List<Entry>>(text);
        }
        catch (JsonException e)
        {
            LocalLog.Error("Registro dos ícones ilegível.", e);
            return null;
        }
    }
}
