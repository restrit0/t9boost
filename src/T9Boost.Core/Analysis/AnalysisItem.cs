using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Analysis;

public enum AnalysisCategory
{
    Cleaning,
    OldFiles,
    Duplicates,
    LargeFiles,
    Programs,
    Development,
    Startup,
    Memory,
    Health,
}

[Flags]
public enum ItemActions
{
    None = 0,
    Open = 1,
    ShowInFolder = 2,
    Delete = 4,
    Transfer = 8,
    Uninstall = 16,
    Disable = 32,
    Close = 64,
    Resolve = 128,
    Exclude = 256,

    PersonalFile = Open | ShowInFolder | Delete | Transfer | Exclude,
}

/// <summary>O que o usuário precisa saber antes de decidir.</summary>
/// <param name="What">O que é, somente quando dá para identificar.</param>
/// <param name="Why">Por que apareceu aqui.</param>
/// <param name="Consequence">O que acontece se for removido.</param>
/// <param name="Recovery">Se dá para voltar atrás.</param>
public sealed record Explanation(string? What, string Why, string Consequence, string Recovery)
{
    public string Summary => What is null ? Why : $"{What} {Why}";
}

/// <summary>Um resultado da análise. Os textos só são montados quando a linha aparece, para que listas enormes continuem leves.</summary>
public sealed class AnalysisItem
{
    private readonly Lazy<Explanation> _explanation;

    public AnalysisItem(Func<Explanation> explain) => _explanation = new(explain, LazyThreadSafetyMode.None);

    /// <summary>Caminho do arquivo ou outra identificação única.</summary>
    public required string Id { get; init; }
    public required AnalysisCategory Category { get; init; }
    public required string Name { get; init; }
    public string Location { get; init; } = "";
    public required string Kind { get; init; }
    public long Size { get; init; }

    /// <summary>O tamanho só será conhecido durante a execução.</summary>
    public bool SizeUnknown { get; init; }
    public required SafetyClass Safety { get; init; }
    public required ItemActions Actions { get; init; }

    /// <summary>Motivo pelo qual o item não pode ser selecionado agora.</summary>
    public string? Refusal { get; init; }

    /// <summary>Vem marcado: somente o que é descartável por definição.</summary>
    public bool Preselected { get; init; }

    /// <summary>Entra na contagem de oportunidades do resumo.</summary>
    public bool IsOpportunity { get; init; } = true;
    public DateTime? ModifiedUtc { get; init; }
    public DateTime? AccessedUtc { get; init; }

    /// <summary>Evidência de uso mais recente, para filtrar por período.</summary>
    public DateTime? LastEvidenceUtc { get; init; }

    /// <summary>Arquivo de onde o Windows tira a miniatura ou o ícone.</summary>
    public string? Picture { get; init; }
    public DuplicateGroup? Group { get; init; }

    /// <summary>Regra, arquivo, programa ou outro objeto que a ação usa.</summary>
    public required object Source { get; init; }

    /// <summary>Informações técnicas, mostradas somente em "Ver detalhes".</summary>
    public IReadOnlyList<(string Label, string Value)> Details { get; init; } = [];

    public Explanation Explanation => _explanation.Value;
    public bool CanSelect => Refusal is null && (Actions & (ItemActions.Delete | ItemActions.Transfer | ItemActions.Uninstall | ItemActions.Disable)) != 0;
    public string Extension => Source is OldFileCandidate or LargeFile or DuplicateFile ? Path.GetExtension(Name).ToLowerInvariant() : "";
    public FileExpectation? File => Source switch
    {
        OldFileCandidate old => old.ToExpectation(),
        LargeFile large => new(large.Path, large.Size, large.ModifiedUtc),
        DuplicateFile copy => copy.ToExpectation(),
        _ => null,
    };
}

/// <summary>Totais do resumo. O espaço que sai do computador, o que só muda de disco e as melhorias sem ganho de espaço ficam separados.</summary>
public sealed record AnalysisTotals(long Recoverable, long Transferable, int RarePrograms, long RareProgramsSize, int Improvements)
{
    public bool HasAnything => Recoverable > 0 || RarePrograms > 0 || Improvements > 0;
}

public sealed record AnalysisResult(IReadOnlyList<AnalysisItem> Items, AnalysisTotals Totals, bool CanTransfer)
{
    // Um arquivo que se encaixa em mais de uma categoria aparece só na primeira desta ordem.
    private static readonly AnalysisCategory[] FileOrder = [AnalysisCategory.Duplicates, AnalysisCategory.OldFiles, AnalysisCategory.LargeFiles];

    /// <summary>Reúne tudo sem contar o mesmo arquivo duas vezes e ordena do maior para o menor.</summary>
    /// <param name="cleaned">Pastas que as regras de limpeza já somam.</param>
    /// <param name="systemDrive">Raiz do disco do Windows, de onde vale a pena transferir. Nulo quando não há outro disco.</param>
    public static AnalysisResult Create(IEnumerable<AnalysisItem> found, IReadOnlyList<string> cleaned, string? systemDrive)
    {
        var all = found.ToList();
        var seen = new HashSet<string>(PathGuard.Comparer);
        var items = all.Where(i => !FileOrder.Contains(i.Category)).ToList();
        foreach (var category in FileOrder)
            items.AddRange(all.Where(i => i.Category == category && !cleaned.Any(c => PathGuard.IsInside(i.Id, c)) && seen.Add(i.Id)));
        var ordered = items.OrderBy(i => i.Category).ThenBy(i => i.Safety == SafetyClass.Protected).ThenByDescending(i => i.IsOpportunity)
            .ThenByDescending(i => i.Group?.RecoverableBytes ?? i.Size).ThenBy(i => i.Group?.Sha256, StringComparer.Ordinal).ToList();
        return new(ordered, Sum(ordered, systemDrive), systemDrive is not null);
    }

    /// <summary>Espaço que a exclusão liberaria. Em um grupo de cópias idênticas, uma sempre fica.</summary>
    public static long Recoverable(IEnumerable<AnalysisItem> items) =>
        items.Where(i => i.CanSelect && i.Group is null && i.Category is AnalysisCategory.Cleaning or AnalysisCategory.OldFiles or AnalysisCategory.Development).Sum(i => i.Size)
        + items.Where(i => i.Group is not null).GroupBy(i => i.Group!.Sha256).Sum(g => Math.Max(0, g.Count() - 1) * g.First().Size);

    public static AnalysisTotals Sum(IReadOnlyList<AnalysisItem> items, string? systemDrive)
    {
        var rare = items.Where(i => i is { Category: AnalysisCategory.Programs, IsOpportunity: true }).ToList();
        return new(Recoverable(items),
            systemDrive is null ? 0 : items.Where(i => i.CanSelect && i.Group is null && (i.Actions & ItemActions.Transfer) != 0 && PathGuard.IsInside(i.Id, systemDrive)).Sum(i => i.Size),
            rare.Count, rare.Sum(i => i.Size),
            items.Count(i => i.IsOpportunity && i.Category is AnalysisCategory.Startup or AnalysisCategory.Memory or AnalysisCategory.Health));
    }

    public static string Title(AnalysisCategory category) => category switch
    {
        AnalysisCategory.Cleaning => "Temporários e caches",
        AnalysisCategory.OldFiles => "Arquivos sem uso",
        AnalysisCategory.Duplicates => "Arquivos duplicados",
        AnalysisCategory.LargeFiles => "Arquivos grandes",
        AnalysisCategory.Programs => "Programas",
        AnalysisCategory.Development => "Resíduos de desenvolvimento",
        AnalysisCategory.Startup => "Abrem com o Windows",
        AnalysisCategory.Memory => "Memória RAM",
        _ => "Saúde e desempenho",
    };

    public static string Describe(AnalysisTotals t, bool canTransfer)
    {
        var parts = new List<string>();
        if (t.RarePrograms > 0) parts.Add(Format.Plural(t.RarePrograms, "programa pouco utilizado", "programas pouco utilizados") + (t.RareProgramsSize > 0 ? $" ({Format.Bytes(t.RareProgramsSize)})" : ""));
        if (canTransfer && t.Transferable > 0) parts.Add($"{Format.Bytes(t.Transferable)} que podem ir para outro disco");
        if (t.Improvements > 0) parts.Add(Format.Plural(t.Improvements, "ponto de desempenho a revisar", "pontos de desempenho a revisar"));
        return string.Join("  ·  ", parts);
    }
}
