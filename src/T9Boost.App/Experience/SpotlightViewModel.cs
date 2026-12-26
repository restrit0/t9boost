using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Search;
using T9Boost.Windows;
using T9Boost.Windows.Desktop;

namespace T9Boost.App.Experience;

/// <param name="Icon">Arquivo ou aplicativo de onde sai o ícone; nulo usa o símbolo.</param>
/// <param name="Folder">Arquivo que "mostrar na pasta" localiza.</param>
public sealed partial class SearchHit(string title, string detail, string kind, string glyph, int score, Action run, string? icon = null, string? folder = null) : ObservableObject
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string Kind { get; } = kind;
    public string Glyph { get; } = glyph;
    public int Score { get; } = score;
    public Action Run { get; } = run;
    public string? Folder { get; } = folder;

    /// <summary>Continua aberta depois da escolha, como ao repetir uma pesquisa do histórico.</summary>
    public bool Stays { get; init; }
    [ObservableProperty] private ImageSource? _picture;

    public void LoadPicture()
    {
        if (icon is not null && Picture is null) Picture = Thumbnails.Request(icon, image => Picture = image);
    }
}

/// <summary>
/// Pesquisa rápida: aplicativos, arquivos do índice do Windows, configurações, páginas do T9Boost, contas, medidas, endereços e ações. Nada
/// do que é digitado sai do computador; só "Pesquisar na internet", quando escolhido, abre o navegador.
/// </summary>
public sealed partial class SpotlightViewModel : ObservableObject, IDisposable
{
    private const int Shown = 8;
    private readonly AppServices _services;
    private readonly ExperienceController _controller;
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly IReadOnlyList<(string Name, string Words, string Glyph, Action Run)> _actions;
    private IReadOnlyList<(InstalledApp App, string Name)> _apps = [];
    private IReadOnlyList<SearchHit> _files = [];
    private string _filesFor = "";
    private bool _disposed, _searching;

    internal SpotlightViewModel(AppServices services, ExperienceController controller)
    {
        (_services, _controller) = (services, controller);
        _pause.Tick += (_, _) =>
        {
            _pause.Stop();
            _ = FindFilesAsync();
        };
        _actions =
        [
            ("Bloquear o computador", "bloquear lock sair", "\uE72E", () => SystemActions.Lock()), ("Capturar a tela", "captura print recorte foto", "\uE7A8", () => SystemActions.Snip()),
            ("Mostrar todas as janelas", "mission control janelas areas de trabalho visao de tarefas", "\uE7C4", () => SystemActions.ShowTaskView()), ("Mostrar a área de trabalho", "minimizar tudo", "\uE75B", () => SystemActions.ToggleDesktop()),
            ("Central de controle", "controle volume brilho wifi", "\uE9E9", controller.OpenControlCenter), ("Notificações do Windows", "avisos calendario", "\uE91C", () => SystemActions.ShowNotifications()),
            ("Suspender", "dormir sleep energia", "\uE708", () => SystemActions.End(SessionEnd.Sleep)), ("Painel de desempenho do T9Boost", "fps temperatura painel flutuante", "\uE9D9", services.Overlay.Toggle),
            ("Gerenciador de Tarefas", "processos task manager", "\uE9F5", () => Shell.OpenTool("taskmgr.exe")), ("Gerenciador de Dispositivos", "drivers device manager", "\uE772", () => Shell.OpenTool("devmgmt.msc")),
        ];
    }

    public ObservableCollection<SearchHit> Hits { get; } = [];
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private SearchHit? _selected;
    [ObservableProperty] private string _note = "";

    public void Start()
    {
        _apps = _controller.Apps;
        Refresh();
        _ = LoadAppsAsync();
    }

    public void Dispose()
    {
        _disposed = true;
        _pause.Stop();
    }

    partial void OnQueryChanged(string value)
    {
        Refresh();
        _pause.Stop();
        if (_services.Settings.Current.Experience.Spotlight.Files && value.Trim().Length >= 2) _pause.Start();
    }

    public void Move(int step)
    {
        if (Hits.Count == 0) return;
        var at = Selected is null ? -1 : Hits.IndexOf(Selected);
        Selected = Hits[(at + step + Hits.Count) % Hits.Count];
    }

    [RelayCommand]
    private void Choose(SearchHit? hit)
    {
        if ((hit ?? Selected) is not { } chosen) return;
        if (chosen.Stays)
        {
            chosen.Run();
            return;
        }

        if (Query.Trim() is { Length: > 0 } text) _controller.Save(e => e with { Spotlight = e.Spotlight.Remember(text) });
        _ = LeaveAsync(chosen.Run);
    }

    /// <summary>Ctrl+Enter mostra o arquivo na pasta dele.</summary>
    [RelayCommand]
    private void ShowInFolder()
    {
        if (Selected?.Folder is { } file) _ = LeaveAsync(() => Shell.ShowInFolder(file));
    }

    [RelayCommand]
    private void ClearHistory()
    {
        _controller.Save(e => e with { Spotlight = e.Spotlight with { History = [] } });
        Refresh();
    }

    public bool HasHistory => Query.Trim().Length == 0 && _services.Settings.Current.Experience.Spotlight.History.Count > 0;

    private async Task LeaveAsync(Action run)
    {
        _controller.ClosePopup();
        await Task.Delay(180);
        run();
    }

    private async Task LoadAppsAsync()
    {
        var apps = await _controller.LoadAppsAsync();
        if (_disposed || ReferenceEquals(apps, _apps)) return;
        _apps = apps;
        Refresh();
    }

    private void Refresh()
    {
        var text = Query.Trim();
        var hits = text.Length == 0 ? History() : [.. Find(text).Concat(_filesFor == text ? _files : []).OrderByDescending(h => h.Score).Take(Shown)];
        if (text.Length > 0) hits.Add(new("Pesquisar na internet", $"\"{text}\" no navegador", "Internet", "\uF6FA", 0, () => Shell.OpenSite(new("https://www.google.com/search?q=" + Uri.EscapeDataString(text)))));
        Hits.Clear();
        foreach (var hit in hits)
        {
            hit.LoadPicture();
            Hits.Add(hit);
        }

        Selected = Hits.FirstOrDefault();
        OnPropertyChanged(nameof(HasHistory));
    }

    private List<SearchHit> History() => [.. _services.Settings.Current.Experience.Spotlight.History.Take(6).Select(h => new SearchHit(h, "", "Recente", "\uE81C", 0, () => Query = h) { Stays = true })];

    private IEnumerable<SearchHit> Find(string text)
    {
        if (Calculator.Evaluate(text) is { } value) yield return Copy(Calculator.Format(value), text, "Conta", "\uE8EF");
        if (UnitConverter.Convert(text) is { } unit) yield return Copy(unit.Text, unit.Detail, "Medida", "\uECC6");
        if (SearchText.Address(text) is { } site) yield return new(site.Host, "Abrir no navegador", "Site", "\uE774", 1100, () => Shell.OpenSite(site));
        var query = SearchText.Fold(text);
        foreach (var (app, name) in _apps)
            if (SearchText.Score(query, name) is > 0 and var score) yield return new(app.Name, "", "Aplicativo", "\uECAA", score + 60, () => Shell.OpenApp(app), app.Address);
        foreach (var (key, title, glyph) in ExperienceController.Pages)
            if (SearchText.Score(query, SearchText.Fold(title)) is > 0 and var score) yield return new(title, "T9Boost", "T9Boost", glyph, score + 20, () => _controller.OpenPage(key));
        foreach (var action in _actions)
            if (Math.Max(SearchText.Score(query, SearchText.Fold(action.Name)), SearchText.Score(query, action.Words) / 2) is > 0 and var score) yield return new(action.Name, "", "Ação", action.Glyph, score, action.Run);
        foreach (var page in SettingsCatalog.Pages)
            if (Math.Max(SearchText.Score(query, SearchText.Fold(page.Name)), SearchText.Score(query, page.Words) / 2) is > 0 and var score) yield return new(page.Name, "Configurações do Windows", "Windows", "\uE713", score - 10, () => Shell.OpenTool(page.Address));

        static SearchHit Copy(string result, string detail, string kind, string glyph) => new(result, $"{detail}  ·  Enter copia", kind, glyph, 1200, () =>
        {
            try
            {
                Clipboard.SetText(result);
            }
            catch (System.Runtime.InteropServices.COMException e)
            {
                LocalLog.Info($"Área de transferência ocupada: {e.Message}");
            }
        });
    }

    /// <summary>Uma consulta por vez; o que for digitado durante ela é procurado em seguida.</summary>
    private async Task FindFilesAsync()
    {
        if (_searching) return;
        _searching = true;
        try
        {
            while (!_disposed && Query.Trim() is { Length: >= 2 } text && text != _filesFor)
            {
                var contents = _services.Settings.Current.Experience.Spotlight.Contents;
                var found = await Task.Run(() => FileIndex.Find(text, contents, 20));
                if (_disposed) return;
                Note = found is null ? "A Pesquisa do Windows está desligada: arquivos não aparecem." : "";
                var query = SearchText.Fold(text);
                _files = [.. (found ?? []).Select((f, i) => new SearchHit(f.Name, Path.GetDirectoryName(f.Path) ?? f.Path, f.IsFolder ? "Pasta" : "Arquivo", f.IsFolder ? "\uE8B7" : "\uE8A5",
                    Math.Max(SearchText.Score(query, SearchText.Fold(f.Name)), 200 - i) - 40, () => Shell.OpenFile(f.Path), f.Path, f.Path))];
                _filesFor = text;
                if (Query.Trim() == text) Refresh();
            }
        }
        catch (Exception e)
        {
            LocalLog.Error("Pesquisa de arquivos.", e);
        }
        finally
        {
            _searching = false;
        }
    }
}
