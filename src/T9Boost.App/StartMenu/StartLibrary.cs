using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Icons;
using T9Boost.Core.Programs;
using T9Boost.Core.StartMenu;
using T9Boost.Windows;
using T9Boost.Windows.StartMenu;

namespace T9Boost.App.StartMenu;

/// <summary>Uma linha ou um quadro do menu: aplicativo, página das Configurações ou ação da pesquisa.</summary>
public abstract partial class StartEntry(string name, string detail) : ObservableObject
{
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public virtual ImageSource? Icon => null;
    public virtual string Glyph => "";

    /// <summary>Marcado pelo teclado durante a pesquisa.</summary>
    [ObservableProperty] private bool _isSelected;
}

/// <summary>Letra que separa os grupos da lista de todos os aplicativos.</summary>
public sealed class StartHeader(string letter) : StartEntry(letter, "");

public sealed class StartItem(StartApp app, StartLibrary library) : StartEntry(app.Name, "Aplicativo")
{
    private ImageSource? _icon;
    private bool _asked;

    public StartApp App { get; } = app;

    /// <summary>A imagem só é pedida quando o item aparece.</summary>
    public override ImageSource? Icon
    {
        get
        {
            if (!_asked) _ = LoadAsync();
            return _icon;
        }
    }

    public async Task LoadAsync()
    {
        if (_asked) return;
        _asked = true;
        _icon = await library.PictureAsync(App);
        if (_icon is null) return;
        OnPropertyChanged(nameof(Icon));
    }

    /// <summary>Os ícones do Windows foram trocados ou devolvidos.</summary>
    public void Forget()
    {
        (_asked, _icon) = (false, null);
        OnPropertyChanged(nameof(Icon));
    }
}

public sealed class StartPage(SettingsPage page) : StartEntry(page.Name, "Configurações")
{
    public string Address { get; } = page.Address;
    public override string Glyph => "\uE713";
}

public sealed class StartFind(string text) : StartEntry($"Procurar “{text}” nos arquivos", "Explorador de Arquivos")
{
    public string Text { get; } = text;
    public override string Glyph => "\uE721";
}

/// <summary>
/// Aplicativos, fixados e aberturas recentes, em memória para o menu abrir na hora. A lista é conferida em segundo plano a cada abertura:
/// um programa instalado agora aparece na seguinte, sem ficar consultando o Windows. Use da linha da interface.
/// </summary>
public sealed class StartLibrary(AppServices services) : IDisposable
{
    private const int IconSize = 96;
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);
    private readonly StartApps _source = new();
    private Dictionary<string, StartItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private Task? _reading;
    private DateTime _readAt;
    private bool _drawnIcons;

    private CustomIcons? _icons;

    public event Action? Changed;

    /// <summary>O ícone destes aplicativos ou jogos foi trocado ou devolvido.</summary>
    public event Action<IReadOnlyList<string>>? IconChanged;

    private CustomIcons Icons => _icons ??= new(services, file => _source.PictureAsync(file, 256));

    public IReadOnlyList<StartItem> All { get; private set; } = [];
    public IReadOnlyList<LaunchRecord> Launches { get; private set; } = [];
    public bool IsReady => All.Count > 0;

    /// <summary>Até os fixados do Windows chegarem, os aplicativos mais comuns ocupam o lugar.</summary>
    public IReadOnlyList<StartItem> Pinned => Items(StartCatalog.Pinned(Apps, services.Settings.Current.StartMenu.Pins ?? StartCatalog.FirstPins(Apps, [], Launches)));
    public IReadOnlyList<StartApp> Apps { get; private set; } = [];
    private IReadOnlyList<string> Pins => services.Settings.Current.StartMenu.Pins ?? [.. Pinned.Select(p => p.App.Id)];

    public IReadOnlyList<StartItem> Items(IEnumerable<StartApp> apps) => [.. apps.Select(a => _items[a.Id])];

    public Task RefreshAsync() => _reading is { IsCompleted: false } running ? running : _reading = DateTime.UtcNow - _readAt < Fresh ? Task.CompletedTask : ReadAsync();

    private async Task ReadAsync()
    {
        try
        {
            var (apps, launches) = (await _source.ReadAsync(), await InstalledPrograms.LaunchesAsync());
            if (apps.Count == 0) return; // O Explorador pode estar reiniciando: fica a lista anterior.
            _readAt = DateTime.UtcNow;
            var drawn = services.Icons.Read() != IconCondition.Original;
            var same = apps.SequenceEqual(Apps) && drawn == _drawnIcons && launches.SequenceEqual(Launches);
            if (drawn != _drawnIcons && _items.TryGetValue(StartCatalog.Explorer, out var explorer))
            {
                _drawnIcons = drawn;
                explorer.Forget();
            }

            (_drawnIcons, Launches) = (drawn, launches);
            if (!same)
            {
                var known = _items;
                _items = apps.ToDictionary(a => a.Id, a => known.GetValueOrDefault(a.Id) is { } item && item.App == a ? item : new StartItem(a, this), StringComparer.OrdinalIgnoreCase);
                (Apps, All) = (apps, [.. apps.Select(a => _items[a.Id])]);
                Changed?.Invoke();
            }

            if (services.Settings.Current.StartMenu.Pins is not null) return;
            // O comando do Windows leva alguns segundos: o menu já funciona enquanto isso.
            var imported = await _source.ImportPinsAsync(apps, services.Paths.DataDirectory);
            LocalLog.Info($"Menu Iniciar: {apps.Count} aplicativos e {imported.Count} fixados trazidos do Windows.");
            if (services.Settings.Current.StartMenu.Pins is null) Save(StartCatalog.FirstPins(apps, imported, launches));
        }
        catch (Exception e)
        {
            LocalLog.Error("Lista de aplicativos do menu Iniciar.", e);
        }
    }

    public bool IsPinned(StartItem item) => StartOrder.Has(Pins, item.App.Id);
    public void Unpin(StartApp app) => Save(StartOrder.Without(Pins, app.Id));

    /// <summary>Fixa ou muda de lugar. Sem o vizinho, vai para o fim.</summary>
    public void Pin(StartApp app, StartItem? before = null) => Save(StartOrder.Place(Pins, app.Id, before?.App.Id));
    public void PinFirst(StartItem item) => Pin(item.App, Pinned.Count > 0 ? Pinned[0] : null);

    /// <summary>Guarda a coluna de jogos do Painel, na ordem escolhida.</summary>
    public void SaveGames(IReadOnlyList<string> games)
    {
        services.Settings.Update(s => s with { StartMenu = s.StartMenu with { Games = games } });
        Changed?.Invoke();
    }

    /// <summary>Descarta a escolha atual e traz de novo os fixados do menu original.</summary>
    public async Task ImportAgainAsync()
    {
        services.Settings.Update(s => s with { StartMenu = s.StartMenu with { Pins = null } });
        _readAt = default;
        await RefreshAsync();
        Changed?.Invoke();
    }

    public bool HasIcon(IReadOnlyList<string> keys) => Icons.Has(keys);
    public ImageSource? IconOf(params IEnumerable<string> keys) => Icons.Find(keys);

    /// <summary>Falso quando o arquivo escolhido não é uma imagem.</summary>
    public async Task<bool> SetIconAsync(IReadOnlyList<string> keys, string file)
    {
        if (!await Icons.SetAsync(keys, file)) return false;
        Tell(keys);
        return true;
    }

    public void ClearIcon(IReadOnlyList<string> keys)
    {
        Icons.Clear(keys);
        Tell(keys);
    }

    private void Tell(IReadOnlyList<string> keys)
    {
        foreach (var key in keys) if (_items.TryGetValue(key, out var item)) item.Forget();
        IconChanged?.Invoke(keys);
    }

    public async Task<ImageSource?> PictureAsync(StartApp app)
    {
        if (IconOf(app.Id) is { } chosen) return chosen;
        // Com os ícones trocados pelo T9Boost, a pasta do menu é a mesma da barra.
        if (app.Id.Equals(StartCatalog.Explorer, StringComparison.OrdinalIgnoreCase) && services.Icons.Read() != IconCondition.Original) return IconsViewModel.Picture(IconCatalog.ExplorerIcon, 128);
        return ToImage(await _source.PictureAsync(app, IconSize));
    }

    /// <param name="source">Caminho de um executável ou de um ícone.</param>
    public Task<AppPicture?> PictureAsync(string source, int size) => _source.PictureAsync(source, size);
    public Task<AppPicture?> PictureAsync(StartApp app, int size) => _source.PictureAsync(app, size);

    public static BitmapSource? ToImage(AppPicture? picture)
    {
        if (picture is null) return null;
        var image = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Pbgra32, null, picture.Pixels, picture.Width * 4);
        image.Freeze();
        return image;
    }

    public void Dispose() => _source.Dispose();

    private void Save(IReadOnlyList<string> pins)
    {
        services.Settings.Update(s => s with { StartMenu = s.StartMenu with { Pins = pins } });
        Changed?.Invoke();
    }
}
