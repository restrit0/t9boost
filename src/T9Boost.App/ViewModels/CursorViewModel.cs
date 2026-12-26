using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Cursors;
using T9Boost.Windows.Cursors;

namespace T9Boost.App.ViewModels;

/// <summary>Um estilo da biblioteca, com amostras lidas dos mesmos arquivos que o Windows vai usar.</summary>
public sealed partial class CursorStyleCard(CursorStyle style) : ObservableObject
{
    public CursorStyle Style { get; } = style;
    public string Name => CursorManager.NameOf(Style);

    public string Note { get; } = style switch
    {
        CursorStyle.Windows => "Os cursores do próprio Windows",
        CursorStyle.MacOS => "Preto com borda branca",
        CursorStyle.Dark => "Grafite, para fundos claros",
        CursorStyle.Light => "Branco, para fundos escuros",
        CursorStyle.Minimal => "Traço fino, sem sombra",
        _ => "Azul elétrico do T9Boost",
    };

    [ObservableProperty] private IReadOnlyList<ImageSource> _samples = [];
    [ObservableProperty] private bool _isSelected;
}

/// <summary>Um estado do ponteiro, com a origem do desenho e o cursor de verdade para testar antes de aplicar.</summary>
public sealed partial class CursorRow(CursorRole role) : ObservableObject
{
    public const string FromStyle = "Do estilo escolhido";
    private bool _loading;

    public CursorRole Role { get; } = role;
    public string Name => CursorRoles.NameOf(Role);
    public Action<CursorRow, string>? Chosen { get; init; }

    [ObservableProperty] private ImageSource? _image;

    /// <summary>O cursor real, usado pelo mouse enquanto passa sobre a linha.</summary>
    [ObservableProperty] private Cursor? _pointer;
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private IReadOnlyList<string> _sources = [];
    [ObservableProperty] private string? _source;

    partial void OnSourceChanged(string? value)
    {
        if (!_loading && value is not null) Chosen?.Invoke(this, value);
    }

    public void Show(CursorChoice? choice)
    {
        _loading = true;
        var styles = Enum.GetValues<CursorStyle>().Select(CursorManager.NameOf);
        Sources = [FromStyle, .. styles, .. choice?.File is null ? [] : new[] { choice.Label ?? "Arquivo importado" }];
        Source = choice is null ? FromStyle : choice.Style is { } style ? CursorManager.NameOf(style) : Sources[^1];
        _loading = false;
    }
}

public sealed partial class CursorViewModel : PageViewModel
{
    private static readonly CursorRole[] SampleRoles = [CursorRole.Arrow, CursorRole.Hand, CursorRole.IBeam, CursorRole.Wait];
    private readonly CursorManager _manager;
    private CursorSettings _draft = new();
    private int _version;

    public CursorViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        _manager = services.Cursors;
        Styles = [.. Enum.GetValues<CursorStyle>().Select(s => new CursorStyleCard(s))];
        Rows = [.. CursorRoles.All.Select(r => new CursorRow(r) { Chosen = Choose })];
    }

    public IReadOnlyList<CursorStyleCard> Styles { get; }
    public IReadOnlyList<CursorRow> Rows { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOn)), NotifyPropertyChangedFor(nameof(StatusText)), NotifyPropertyChangedFor(nameof(StatusColor))]
    private CursorCondition _condition;

    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private double _size = 1;
    [ObservableProperty] private string _sizeText = "";
    [ObservableProperty] private ImageSource? _sizeSample;

    public bool IsOn => Condition != CursorCondition.Original;
    public string StatusText => Condition switch { CursorCondition.Applied => "Aplicado", CursorCondition.ChangedOutside => "Trocado fora do T9Boost", _ => "Original" };
    public string StatusColor => Condition switch { CursorCondition.Applied => "Good", CursorCondition.ChangedOutside => "Warn", _ => "Muted" };

    public override void OnShown() => _ = ReloadAsync(Services.Settings.Current.Cursor);

    /// <summary>Só a situação, para o botão geral da página.</summary>
    public void RefreshCondition() => Condition = _manager.Read().Condition;

    [RelayCommand]
    private Task Select(CursorStyleCard card) => ReloadAsync(_draft with { Style = card.Style, Choices = [] });

    [RelayCommand]
    private async Task ApplyStyle(CursorStyleCard card)
    {
        _draft = _draft with { Style = card.Style, Choices = [] };
        await Apply();
    }

    /// <summary>Aplica uma escolha pronta, como a de um tema salvo.</summary>
    internal async Task ApplyAsync(CursorSettings wanted)
    {
        _draft = wanted;
        await Apply();
    }

    [RelayCommand]
    private async Task Apply()
    {
        if (Services.Settings.Current.SimulationMode)
        {
            Ui.Notify("Modo de simulação: o ponteiro não foi alterado.");
            return;
        }

        var wanted = _draft;
        if (await RunAsync("Aplicando o cursor...", _ => Task.Run(() => _manager.Apply(wanted))))
        {
            Services.Settings.Update(s => s with { Cursor = wanted });
            Services.Journal.RecordAdjustment("Cursor aplicado", $"{(wanted.Choices.Count > 0 ? "Personalizado a partir de " : "")}{CursorManager.NameOf(wanted.Style)}.");
            Ui.Notify(wanted.Size is null ? "Cursor aplicado. Ele continua depois de reiniciar o PC." : "Cursor aplicado. Se o tamanho não mudar na hora, saia da conta do Windows e entre de novo.", NoticeKind.Success);
        }

        await ReloadAsync(wanted);
    }

    [RelayCommand]
    public async Task Restore()
    {
        if (Services.Settings.Current.SimulationMode)
        {
            Ui.Notify("Modo de simulação: o ponteiro não foi alterado.");
            return;
        }

        if (await RunAsync("Restaurando o cursor original...", _ => Task.Run(_manager.Restore)))
        {
            Services.Settings.Update(s => s with { Cursor = new() });
            Ui.Notify("Cursor original restaurado.", NoticeKind.Success);
        }

        await ReloadAsync(Services.Settings.Current.Cursor);
    }

    [RelayCommand] private Task Discard() => ReloadAsync(Services.Settings.Current.Cursor);

    [RelayCommand]
    private async Task Import(CursorRow row)
    {
        if (Ui.PickOpenFile($"Cursor para {row.Name}", Filter) is { } file) await ImportAsync([(row.Role, file)]);
    }

    /// <summary>Vários arquivos de uma vez: o nome de cada um indica o estado.</summary>
    [RelayCommand]
    private async Task ImportMany()
    {
        var files = Ui.PickOpenFiles("Importar cursores", Filter);
        if (files.Count == 0) return;
        var known = files.Select(f => (Role: CursorRoles.Guess(f), File: f)).ToList();
        var chosen = known.Where(k => k.Role is not null).DistinctBy(k => k.Role).Select(k => (k.Role!.Value, k.File)).ToList();
        await ImportAsync(chosen);
        var ignored = files.Count - chosen.Count;
        if (ignored > 0) Ui.Notify($"{Format.Plural(ignored, "arquivo ficou de fora", "arquivos ficaram de fora")}: o nome não indica o estado ou ele se repete. Use Importar na linha certa.", NoticeKind.Warning);
    }

    private const string Filter = "Cursores (*.cur;*.ani)|*.cur;*.ani";

    internal async Task ImportAsync(IReadOnlyList<(CursorRole Role, string File)> files)
    {
        var next = _draft;
        if (await RunAsync("Conferindo os arquivos...", _ => Task.Run(() =>
        {
            foreach (var (role, file) in files) next = next.With(role, _manager.Import(role, file));
        }))) await ReloadAsync(next);
    }

    private void Choose(CursorRow row, string source)
    {
        CursorChoice? choice = null;
        if (source != CursorRow.FromStyle)
        {
            var styles = Enum.GetValues<CursorStyle>().Where(s => CursorManager.NameOf(s) == source).ToList();
            if (styles.Count == 0) return; // O arquivo importado, que já era a escolha.
            choice = new(row.Role, styles[0], null, null);
        }

        _ = ReloadAsync(_draft.With(row.Role, choice));
    }

    partial void OnSizeChanged(double value)
    {
        if ((int)value == Level(_draft)) return;
        _draft = _draft with { Size = (int)value };
        ShowSize();
        HasChanges = Differs();
    }

    private bool Differs() => Condition != CursorCondition.Applied ? Condition == CursorCondition.ChangedOutside || !Same(_draft, new()) : !Same(_draft, Services.Settings.Current.Cursor);
    private static bool Same(CursorSettings a, CursorSettings b) => a.Style == b.Style && a.Size == b.Size && a.Choices.SequenceEqual(b.Choices);

    /// <summary>O tamanho escolhido ou, sem escolha, o que o Windows usa agora.</summary>
    private int Level(CursorSettings settings) => settings.Size ?? (((_pixels ?? 32) - 32) / 16) + 1;
    private int? _pixels;

    private void ShowSize()
    {
        var level = Level(_draft);
        SizeText = $"{level} de {CursorSettings.MaximumSize}";
        var (settings, manager) = (_draft, _manager);
        _ = Task.Run(() => Picture(manager.FileFor(settings, CursorRole.Arrow), CursorSettings.Pixels(level))).ContinueWith(t => SizeSample = t.IsCompletedSuccessfully ? t.Result : null, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Mostra um rascunho. Os arquivos são criados e abertos fora da interface.</summary>
    private async Task ReloadAsync(CursorSettings draft)
    {
        var version = ++_version;
        _draft = draft;
        var (files, images, samples, reading) = await Task.Run(() =>
        {
            var files = CursorRoles.All.ToDictionary(r => r, r => _manager.FileFor(draft, r));
            var samples = Styles.All(s => s.Samples.Count > 0) ? null : Styles.ToDictionary(s => s.Style, s => (IReadOnlyList<ImageSource>)[.. SampleRoles.Select(r => Picture(_manager.FileFor(new() { Style = s.Style }, r), 32)).OfType<ImageSource>()]);
            return (files, files.ToDictionary(f => f.Key, f => Picture(f.Value, 48)), samples, _manager.Read());
        });
        if (version != _version) return; // Uma escolha mais nova já está a caminho.
        (Condition, _pixels) = (reading.Condition, reading.Current.Pixels);
        foreach (var card in Styles)
        {
            if (samples is not null) card.Samples = samples[card.Style];
            card.IsSelected = card.Style == draft.Style;
        }

        foreach (var row in Rows)
        {
            var file = files[row.Role];
            var previous = row.Pointer;
            row.Image = images[row.Role];
            row.Pointer = Pointer(row.Role, file);
            if (previous is not null && !ReferenceEquals(previous, Cursors.IBeam) && !ReferenceEquals(previous, Cursors.Cross)) previous.Dispose();
            row.Note = file.Text.Length == 0 ? "Desenhado pelo próprio Windows" : file.Text.EndsWith(".ani", StringComparison.OrdinalIgnoreCase) ? "Animado" : "";
            row.Show(draft.For(row.Role));
        }

        // O tamanho pode ter mudado enquanto os arquivos eram abertos: vale o rascunho de agora, não o do começo.
        Size = Level(_draft);
        ShowSize();
        HasChanges = Differs();
    }

    private static Cursor? Pointer(CursorRole role, CursorValue file)
    {
        if (file.Text.Length == 0) return role == CursorRole.IBeam ? Cursors.IBeam : Cursors.Cross;
        try
        {
            return new Cursor(Environment.ExpandEnvironmentVariables(file.Text), scaleWithDpi: true);
        }
        catch (Exception e) when (e is ArgumentException or IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>A imagem que o Windows abre do arquivo, no tamanho pedido.</summary>
    private static BitmapSource? Picture(CursorValue file, int size)
    {
        if (file.Text.Length == 0) return null;
        using var cursor = WindowsCursorSystem.Load(Environment.ExpandEnvironmentVariables(file.Text), size);
        if (cursor.IsInvalid) return null;
        var image = Imaging.CreateBitmapSourceFromHIcon(cursor.DangerousGetHandle(), Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();
        return image;
    }
}
