using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using T9Boost.App.Services;
using T9Boost.Core.Analysis;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.App.ViewModels;

/// <summary>Cabeçalho de uma categoria: contagem, espaço e seleção em massa.</summary>
public sealed partial class SectionRow(AnalysisCategory category, AnalysisViewModel owner) : ObservableObject
{
    private bool? _isSelected = false;

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _selection = "";
    [ObservableProperty] private bool _canSelect;

    public AnalysisCategory Category { get; } = category;
    public string Title { get; } = AnalysisResult.Title(category);
    public string Glyph { get; } = category switch
    {
        AnalysisCategory.Cleaning => "\uEA99", AnalysisCategory.OldFiles => "\uE81C", AnalysisCategory.Duplicates => "\uE8C8", AnalysisCategory.LargeFiles => "\uEDA2", AnalysisCategory.Programs => "\uE71D",
        AnalysisCategory.Development => "\uE943", AnalysisCategory.Startup => "\uE7E8", AnalysisCategory.Memory => "\uE964", _ => "\uE9D9",
    };

    public bool ShowAll { get; set; }
    public bool HasCopies => Category == AnalysisCategory.Duplicates;

    public bool? IsSelected
    {
        get => _isSelected;
        set
        {
            if (value is { } select) owner.SelectSection(this, select);
        }
    }

    internal void ShowState(bool? selected, string text)
    {
        (_isSelected, Selection) = (selected, text);
        OnPropertyChanged(nameof(IsSelected));
    }
}

/// <summary>Título de um conjunto de cópias idênticas.</summary>
public sealed record CopiesRow(string Text);

/// <summary>Abre o restante de uma categoria.</summary>
public sealed record MoreRow(SectionRow Section, string Text);

public sealed partial class ResultRow(AnalysisItem item, AnalysisViewModel owner) : ObservableObject
{
    private bool _isSelected = item is { Preselected: true, CanSelect: true };
    private ImageSource? _picture;
    private bool _requested;

    [ObservableProperty] private bool _isExpanded;

    public AnalysisItem Item { get; } = item;
    public bool CanSelect => Item.CanSelect;
    public string Size => Item.Category is AnalysisCategory.Startup or AnalysisCategory.Health ? "" : Item.SizeUnknown ? "A verificar" : Item.Source is OldFileCandidate { Category: FileCategory.EmptyFolder } ? "Vazia" : Format.Bytes(Item.Size);
    public string Place => Item.Location.Length == 0 ? Item.Kind : $"{Item.Kind}  ·  {Item.Location}";
    public string StatusLabel => Item.Safety switch { SafetyClass.Safe => "Seguro para limpar", SafetyClass.Protected => "Protegido", _ => "Revisar" };
    public string StatusColor => Item.Safety switch { SafetyClass.Safe => "Good", SafetyClass.Protected => "Muted", _ => "Warn" };
    public bool CanOpen => Has(ItemActions.Open);
    public bool CanShow => Has(ItemActions.ShowInFolder);
    public bool CanTransfer => Has(ItemActions.Transfer) && CanSelect;
    public bool CanExclude => Has(ItemActions.Exclude);
    public bool CanAct => Item.Refusal is null && ActLabel.Length > 0;
    public bool IsDestructive => Has(ItemActions.Delete) || Has(ItemActions.Uninstall);

    public string ActLabel => Has(ItemActions.Delete) ? Item.Category == AnalysisCategory.Cleaning ? "Limpar" : "Apagar" : Has(ItemActions.Uninstall) ? "Desinstalar" : Has(ItemActions.Disable) ? "Não abrir sozinho"
        : Has(ItemActions.Close) ? "Fechar programa" : Has(ItemActions.Resolve) ? "Resolver" : "";

    public IReadOnlyList<DialogLine> Details =>
    [
        .. Item.File is null ? [] : new DialogLine[] { new("Última modificação", Format.Date(Item.ModifiedUtc)), new("Último acesso", Item.AccessedUtc is null ? "O Windows não registra" : Format.Date(Item.AccessedUtc)) },
        .. Item.Details.Select(d => new DialogLine(d.Label, d.Value)),
    ];

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value == _isSelected) return;
            if (value && !owner.MaySelect(this)) OnPropertyChanged();
            else
            {
                SetSilently(value);
                owner.OnSelectionChanged();
            }
        }
    }

    /// <summary>Altera sem recalcular os totais a cada linha; usado pela seleção em massa.</summary>
    internal void SetSilently(bool value) => SetProperty(ref _isSelected, value && CanSelect, nameof(IsSelected));

    /// <summary>Miniatura ou ícone do Windows, pedido somente quando a linha aparece.</summary>
    public ImageSource? Picture
    {
        get
        {
            if (_requested || Item.Picture is null) return _picture;
            _requested = true;
            return _picture = Thumbnails.Request(Item.Picture, image => SetProperty(ref _picture, image, nameof(Picture)));
        }
    }

    public string FallbackGlyph => Item.Category switch { AnalysisCategory.Cleaning => "\uEA99", AnalysisCategory.Programs or AnalysisCategory.Startup or AnalysisCategory.Memory => "\uE71D", AnalysisCategory.Health => "\uE9D9", AnalysisCategory.Development => "\uE8B7", _ => "\uE8A5" };

    private bool Has(ItemActions action) => (Item.Actions & action) != 0;
}

/// <summary>Troca só o trecho que mudou, para que abrir uma categoria não mova a rolagem nem recrie as linhas visíveis.</summary>
public sealed class RowList : ObservableCollection<object>
{
    private const int LargestStep = 2000;

    public void Show(IReadOnlyList<object> next)
    {
        var start = 0;
        while (start < Count && start < next.Count && Equals(this[start], next[start])) start++;
        var tail = 0;
        while (tail < Count - start && tail < next.Count - start && Equals(this[Count - 1 - tail], next[next.Count - 1 - tail])) tail++;
        var (remove, insert) = (Count - start - tail, next.Count - start - tail);
        if (remove + insert <= LargestStep)
        {
            for (var i = 0; i < remove; i++) RemoveAt(start + remove - 1 - i);
            for (var i = 0; i < insert; i++) Insert(start + i, next[start + i]);
            return;
        }

        Items.Clear();
        foreach (var item in next) Items.Add(item);
        OnPropertyChanged(new(nameof(Count)));
        OnPropertyChanged(new("Item[]"));
        OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }
}
