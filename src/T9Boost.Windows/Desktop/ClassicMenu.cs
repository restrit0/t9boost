using System.Runtime.InteropServices;

namespace T9Boost.Windows.Desktop;

/// <param name="Command">Zero em um submenu.</param>
public sealed record MenuEntry(string Text, string Shortcut, uint Command, bool Enabled, bool Checked, bool IsSeparator, nint Submenu, int Position);

/// <summary>
/// Menus dos programas que usam o menu clássico do Windows. Só esses podem ser lidos e acionados de fora; navegadores, aplicativos da Loja e
/// programas com faixa de opções desenham os próprios menus, e para eles não há nada a mostrar.
/// </summary>
public static unsafe partial class ClassicMenu
{
    private const uint InitializeMenu = 0x116, InitializePopup = 0x117, Command = 0x111;
    private const int MaximumItems = 200;

    /// <summary>Os títulos da barra de menus: Arquivo, Editar e assim por diante. Vazio quando o programa não tem um menu clássico.</summary>
    public static IReadOnlyList<MenuEntry> Bar(nint window)
    {
        var menu = GetMenu(window);
        return menu == 0 || IsMenu(menu) == 0 ? [] : [.. Items(menu).Where(i => i is { IsSeparator: false, Text.Length: > 0 })];
    }

    /// <summary>Pede ao programa que atualize o submenu, como o Windows faz ao abri-lo, e lê os itens. Não espera um programa travado.</summary>
    public static IReadOnlyList<MenuEntry> Open(nint window, MenuEntry entry)
    {
        if (entry.Submenu == 0) return [];
        const uint abortIfHung = 2;
        // Alguns programas só atualizam as marcas e os itens desativados com o primeiro aviso, o da barra inteira.
        if (SendMessageTimeout(window, InitializeMenu, GetMenu(window), 0, abortIfHung, 300, out _) == 0) return [];
        _ = SendMessageTimeout(window, InitializePopup, entry.Submenu, entry.Position, abortIfHung, 300, out _);
        // Itens desenhados pelo próprio programa não têm texto que possa ser lido: melhor não mostrar o que não se sabe o que é.
        return IsMenu(entry.Submenu) == 0 ? [] : [.. Items(entry.Submenu).Where(i => i.IsSeparator || i.Text.Length > 0)];
    }

    /// <summary>Falso quando o Windows recusa, como em um programa aberto como administrador.</summary>
    public static bool Invoke(nint window, MenuEntry entry) => entry is { Enabled: true, Submenu: 0, Command: > 0 } && PostMessage(window, Command, (nint)entry.Command, 0) != 0;

    private static List<MenuEntry> Items(nint menu)
    {
        const uint byPosition = 0x400, grayed = 1, disabled = 2, isChecked = 8, ownerDrawn = 0x100, separator = 0x800, popup = 0x10, invalid = uint.MaxValue;
        var items = new List<MenuEntry>();
        var count = Math.Min(GetMenuItemCount(menu), MaximumItems);
        var buffer = stackalloc char[256];
        for (var i = 0; i < count; i++)
        {
            var state = GetMenuState(menu, (uint)i, byPosition);
            if (state == invalid) continue;
            var submenu = (state & popup) != 0 ? GetSubMenu(menu, i) : 0;
            if (submenu == 0 && (state & separator) != 0)
            {
                items.Add(new("", "", 0, false, false, true, 0, i));
                continue;
            }

            var text = (state & ownerDrawn) != 0 ? "" : new string(buffer, 0, GetMenuString(menu, (uint)i, buffer, 256, byPosition));
            var parts = text.Split('\t', 2);
            // Em um submenu, a parte alta da situação é a quantidade de itens.
            var flags = submenu != 0 ? state & 0xFF : state;
            items.Add(new(Clean(parts[0]), parts.Length > 1 ? parts[1].Trim() : "", submenu != 0 ? 0 : GetMenuItemID(menu, i), (flags & (grayed | disabled)) == 0, (flags & isChecked) != 0, false, submenu, i));
        }

        return items;
    }

    /// <summary>Tira a marca da tecla de acesso: "&amp;Arquivo" vira "Arquivo".</summary>
    private static string Clean(string text) => text.Replace("&&", "\u0001", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal).Replace('\u0001', '&').Trim();

    [LibraryImport("user32.dll")]
    private static partial nint GetMenu(nint window);

    [LibraryImport("user32.dll")]
    private static partial int IsMenu(nint menu);

    [LibraryImport("user32.dll")]
    private static partial int GetMenuItemCount(nint menu);

    [LibraryImport("user32.dll")]
    private static partial uint GetMenuItemID(nint menu, int position);

    [LibraryImport("user32.dll")]
    private static partial uint GetMenuState(nint menu, uint item, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint GetSubMenu(nint menu, int position);

    [LibraryImport("user32.dll", EntryPoint = "GetMenuStringW")]
    private static partial int GetMenuString(nint menu, uint item, char* text, int length, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint result);
}
