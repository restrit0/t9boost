namespace T9Boost.Core.Cursors;

/// <summary>Estados do ponteiro que o Windows permite trocar. Os nomes são os mesmos do registro, em "Control Panel\Cursors".</summary>
public enum CursorRole
{
    Arrow,
    Hand,
    IBeam,
    AppStarting,
    Wait,
    SizeNS,
    SizeWE,
    SizeNWSE,
    SizeNESW,
    SizeAll,
    Crosshair,
    No,
    Help,
    NWPen,
    UpArrow,
    Pin,
    Person,
}

public static class CursorRoles
{
    public static IReadOnlyList<CursorRole> All { get; } = Enum.GetValues<CursorRole>();

    public static string NameOf(CursorRole role) => role switch
    {
        CursorRole.Arrow => "Seleção normal",
        CursorRole.Hand => "Link",
        CursorRole.IBeam => "Texto",
        CursorRole.AppStarting => "Trabalhando em segundo plano",
        CursorRole.Wait => "Carregando",
        CursorRole.SizeNS => "Redimensionar na vertical",
        CursorRole.SizeWE => "Redimensionar na horizontal",
        CursorRole.SizeNWSE => "Redimensionar na diagonal ↘",
        CursorRole.SizeNESW => "Redimensionar na diagonal ↙",
        CursorRole.SizeAll => "Mover",
        CursorRole.Crosshair => "Seleção de precisão",
        CursorRole.No => "Indisponível",
        CursorRole.Help => "Ajuda",
        CursorRole.NWPen => "Escrita à mão",
        CursorRole.UpArrow => "Seleção alternativa",
        CursorRole.Pin => "Escolher local",
        _ => "Escolher pessoa",
    };

    // Trechos de nomes de arquivo comuns nos pacotes de cursores, em inglês e português. Os mais específicos vêm antes.
    private static readonly (string Part, CursorRole Role)[] Names =
    [
        ("appstarting", CursorRole.AppStarting), ("working", CursorRole.AppStarting), ("background", CursorRole.AppStarting), ("progress", CursorRole.AppStarting), ("segundo plano", CursorRole.AppStarting),
        ("sizenwse", CursorRole.SizeNWSE), ("nwse", CursorRole.SizeNWSE), ("dgn1", CursorRole.SizeNWSE), ("diagonal1", CursorRole.SizeNWSE), ("diagonal resize 1", CursorRole.SizeNWSE),
        ("sizenesw", CursorRole.SizeNESW), ("nesw", CursorRole.SizeNESW), ("dgn2", CursorRole.SizeNESW), ("diagonal2", CursorRole.SizeNESW), ("diagonal resize 2", CursorRole.SizeNESW),
        ("sizens", CursorRole.SizeNS), ("vertical", CursorRole.SizeNS), ("vert", CursorRole.SizeNS), ("sizewe", CursorRole.SizeWE), ("horizontal", CursorRole.SizeWE), ("horz", CursorRole.SizeWE),
        ("sizeall", CursorRole.SizeAll), ("move", CursorRole.SizeAll), ("mover", CursorRole.SizeAll), ("crosshair", CursorRole.Crosshair), ("precision", CursorRole.Crosshair), ("precisao", CursorRole.Crosshair), ("cross", CursorRole.Crosshair),
        ("unavailable", CursorRole.No), ("unavail", CursorRole.No), ("indisponivel", CursorRole.No), ("forbidden", CursorRole.No), ("handwriting", CursorRole.NWPen), ("nwpen", CursorRole.NWPen), ("pen", CursorRole.NWPen), ("pencil", CursorRole.NWPen),
        ("ibeam", CursorRole.IBeam), ("beam", CursorRole.IBeam), ("text", CursorRole.IBeam), ("texto", CursorRole.IBeam), ("link", CursorRole.Hand), ("hand", CursorRole.Hand), ("pointer", CursorRole.Hand), ("busy", CursorRole.Wait),
        ("wait", CursorRole.Wait), ("loading", CursorRole.Wait), ("carregando", CursorRole.Wait), ("help", CursorRole.Help), ("ajuda", CursorRole.Help), ("alternate", CursorRole.UpArrow), ("uparrow", CursorRole.UpArrow),
        ("location", CursorRole.Pin), ("pin", CursorRole.Pin), ("person", CursorRole.Person), ("arrow", CursorRole.Arrow), ("normal", CursorRole.Arrow), ("default", CursorRole.Arrow), ("seta", CursorRole.Arrow), ("no", CursorRole.No),
    ];

    /// <summary>O estado que o nome do arquivo sugere; nulo quando não dá para saber. O usuário sempre pode trocar depois.</summary>
    public static CursorRole? Guess(string fileName)
    {
        var name = " " + string.Concat(Path.GetFileNameWithoutExtension(fileName).Normalize(System.Text.NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')) + " ";
        foreach (var (part, role) in Names)
            if (part.Length > 4 ? name.Contains(part, StringComparison.Ordinal) : name.Contains($" {part}", StringComparison.Ordinal) && !char.IsLetter(name[name.IndexOf($" {part}", StringComparison.Ordinal) + part.Length + 1])) return role;
        return null;
    }
}
