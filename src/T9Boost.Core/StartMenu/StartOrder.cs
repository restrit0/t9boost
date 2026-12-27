namespace T9Boost.Core.StartMenu;

/// <summary>Ordem das listas do menu. Itens que não existem mais ficam guardados no lugar deles: um programa reinstalado volta para onde estava.</summary>
public static class StartOrder
{
    /// <summary>Põe ou move um item para antes de outro; sem o outro, para o fim.</summary>
    public static IReadOnlyList<string> Place(IReadOnlyList<string> keys, string key, string? before)
    {
        if (Same(key, before)) return keys;
        var rest = Without(keys, key).ToList();
        var at = before is null ? -1 : rest.FindIndex(k => Same(k, before));
        rest.Insert(at < 0 ? rest.Count : at, key);
        return rest;
    }

    public static IReadOnlyList<string> Without(IReadOnlyList<string> keys, string key) => [.. keys.Where(k => !Same(k, key))];
    public static bool Has(IReadOnlyList<string> keys, string key) => keys.Any(k => Same(k, key));
    private static bool Same(string key, string? other) => key.Equals(other, StringComparison.OrdinalIgnoreCase);
}
