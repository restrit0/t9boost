using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Cursors;
using T9Boost.Core.Experience;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Core.Widgets;

namespace T9Boost.App.ViewModels;

/// <summary>
/// macOS Experience: liga de uma vez a barra superior, a central de controle, a pesquisa, o vidro, os widgets e o cursor, e reúne os ajustes
/// das partes que são do próprio T9Boost.
/// </summary>
public sealed partial class ExperienceViewModel : PageViewModel
{
    private const string ThemeFilter = "Tema do T9Boost (*.t9tema)|*.t9tema";
    private static readonly (CornerAction Action, string Name)[] Actions =
    [
        (CornerAction.None, "Nada"), (CornerAction.MissionControl, "Todas as janelas"), (CornerAction.ShowDesktop, "Área de trabalho"), (CornerAction.Spotlight, "Pesquisa"), (CornerAction.ControlCenter, "Central de controle"),
        (CornerAction.Notifications, "Notificações"), (CornerAction.Widgets, "Widgets"), (CornerAction.OpenT9Boost, "Abrir o T9Boost"), (CornerAction.ScreenSaver, "Protetor de tela"), (CornerAction.Lock, "Bloquear"),
    ];

    private readonly GlassViewModel _glass;
    private readonly WidgetsViewModel _widgets;
    private readonly CursorViewModel _cursor;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    public ExperienceViewModel(AppServices services, IUserInterface ui, GlassViewModel glass, WidgetsViewModel widgets, CursorViewModel cursor) : base(services, ui)
    {
        (_glass, _widgets, _cursor) = (glass, widgets, cursor);
        services.Experience.Changed += () => _dispatcher.BeginInvoke(Refresh);
        services.Settings.Changed += _ => _dispatcher.BeginInvoke(Refresh);
    }

    private ExperienceSettings O => Services.Settings.Current.Experience;

    public bool IsOn => O.Enabled;
    public string StatusText => !IsOn ? "Desativado" : Services.Experience.IsHeldByGame ? "Suspenso durante o jogo" : "Ativado";
    public string StatusColor => !IsOn ? "Muted" : Services.Experience.IsHeldByGame ? "Accent" : "Good";
    public ExperienceProfile Profile => O.Profile;
    public SurfaceSettings Surface => O.Surface;
    public string ProfileNote => O.Profile switch
    {
        ExperienceProfile.Full => "Vidro intenso no Windows, dock flutuante, widgets e cursor no estilo do macOS. É o que mais usa a placa de vídeo.",
        ExperienceProfile.Balanced => "Vidro leve no Windows, dock flutuante e widgets. Mantém o seu cursor.",
        _ => "Só a barra superior, a central e a pesquisa, sem desfoque nem animações. Não baixa nada e não muda o Windows.",
    };

    public double Opacity { get => Surface.Opacity; set => SetSurface(s => s with { Opacity = (int)value }); }
    public double Blur { get => Surface.Blur; set => SetSurface(s => s with { Blur = (int)value }); }
    public double Reflection { get => Surface.Reflection; set => SetSurface(s => s with { Reflection = (int)value }); }
    public double Shadow { get => Surface.Shadow; set => SetSurface(s => s with { Shadow = (int)value }); }
    public double Radius { get => Surface.Radius; set => SetSurface(s => s with { Radius = (int)value }); }
    public bool Animations { get => Surface.Animations; set => SetSurface(s => s with { Animations = value }); }

    public bool HasMenuBar { get => O.MenuBar.Enabled; set => SetBar(b => b with { Enabled = value }); }
    public double BarOpacity { get => O.MenuBar.Opacity; set => SetBar(b => b with { Opacity = (int)value }); }
    public bool AutoHide { get => O.MenuBar.AutoHide; set => SetBar(b => b with { AutoHide = value }); }
    public bool AllMonitors { get => O.MenuBar.AllMonitors; set => SetBar(b => b with { AllMonitors = value }); }
    public bool AppMenus { get => O.MenuBar.AppMenus; set => SetBar(b => b with { AppMenus = value }); }
    public bool ShowSystem { get => O.MenuBar.ShowSystem; set => SetBar(b => b with { ShowSystem = value }); }
    public bool ShowDate { get => O.MenuBar.ShowDate; set => SetBar(b => b with { ShowDate = value }); }

    public bool HasControlCenter { get => O.ControlCenter; set => Set(e => e with { ControlCenter = value }); }
    public string CenterHotkey { get => O.ControlCenterHotkey; set => Set(e => e with { ControlCenterHotkey = value }); }
    public string CenterNote => Note(O.ControlCenter, O.ControlCenterHotkey, Services.Experience.HasCenterKey);
    public bool HasSpotlight { get => O.Spotlight.Enabled; set => SetSearch(s => s with { Enabled = value }); }
    public string SpotlightHotkey { get => O.Spotlight.Hotkey; set => SetSearch(s => s with { Hotkey = value }); }
    public string SpotlightNote => Note(O.Spotlight.Enabled, O.Spotlight.Hotkey, Services.Experience.HasSpotlightKey);
    public bool SearchFiles { get => O.Spotlight.Files; set => SetSearch(s => s with { Files = value }); }
    public bool SearchContents { get => O.Spotlight.Contents; set => SetSearch(s => s with { Contents = value }); }
    public bool KeepHistory { get => O.Spotlight.KeepHistory; set => SetSearch(s => s with { KeepHistory = value, History = value ? s.History : [] }); }

    public IReadOnlyList<string> CornerNames { get; } = [.. Actions.Select(a => a.Name)];
    public string TopLeft { get => NameOf(O.Corners.TopLeft); set => SetCorners(c => c with { TopLeft = ActionOf(value) }); }
    public string TopRight { get => NameOf(O.Corners.TopRight); set => SetCorners(c => c with { TopRight = ActionOf(value) }); }
    public string BottomLeft { get => NameOf(O.Corners.BottomLeft); set => SetCorners(c => c with { BottomLeft = ActionOf(value) }); }
    public string BottomRight { get => NameOf(O.Corners.BottomRight); set => SetCorners(c => c with { BottomRight = ActionOf(value) }); }

    public IReadOnlyList<ExperienceTheme> Themes => O.Saved;
    [ObservableProperty] private string _themeName = "";

    public void Refresh() => OnPropertyChanged(string.Empty);
    public override void OnShown() => Refresh();

    // ---- Ligar, desligar e perfis

    [RelayCommand]
    private Task Toggle() => IsOn ? TurnOffAsync() : TurnOnAsync();

    /// <summary>As superfícies do T9Boost aparecem na hora. O que muda o Windows vem em seguida, com a confirmação que cada parte já pede.</summary>
    internal async Task TurnOnAsync()
    {
        if (Simulated()) return;
        Services.Experience.SetEnabled(true);
        await StartPartsAsync();
    }

    /// <summary>Desfaz só o que a experiência ligou. O que o usuário já usava antes continua.</summary>
    internal async Task TurnOffAsync()
    {
        Services.Experience.SetEnabled(false);
        await StopPartsAsync();
        Ui.Notify(O.Started == ExperienceParts.None ? "macOS Experience desativado." : "Barra, central e pesquisa desativadas. Uma parte ainda não pôde ser desfeita: veja Glass & Dock.", O.Started == ExperienceParts.None ? NoticeKind.Success : NoticeKind.Warning);
    }

    [RelayCommand]
    private async Task SetProfile(string name)
    {
        var profile = Enum.Parse<ExperienceProfile>(name);
        if (profile == O.Profile) return;
        if (IsOn && Simulated()) return;
        Set(e => e.With(profile));
        if (!IsOn) return;
        if (profile == ExperienceProfile.Lite) await StopPartsAsync();
        else await StartPartsAsync();
    }

    [RelayCommand]
    private void ResetSurface() => Set(e => e.With(e.Profile));

    /// <summary>Volta tudo ao original, inclusive o que foi ligado fora daqui.</summary>
    [RelayCommand]
    private async Task RestoreWindows()
    {
        if (!await Ui.ConfirmAsync(new("Voltar ao Windows original?", "A barra superior, o vidro, o dock, os widgets e o cursor são desligados. Seus ajustes e temas salvos continuam guardados.", [], "Restaurar"))) return;
        Services.Experience.SetEnabled(false);
        if (_widgets.IsOn) Services.Widgets.SetEnabled(false);
        _cursor.RefreshCondition();
        if (_cursor.IsOn) await _cursor.Restore();
        if (_glass.IsOn) await _glass.TurnOffAsync();
        Set(e => e with { Started = ExperienceParts.None });
        Ui.Notify("Aparência original do Windows restaurada.", NoticeKind.Success);
    }

    private async Task StartPartsAsync()
    {
        if (O.Profile == ExperienceProfile.Lite) return;
        var full = O.Profile == ExperienceProfile.Full;
        if (!_widgets.IsOn)
        {
            _widgets.TurnOn();
            if (_widgets.IsOn) Mark(ExperienceParts.Widgets);
        }

        if (full)
        {
            _cursor.RefreshCondition();
            if (!_cursor.IsOn && _cursor.Styles.FirstOrDefault(s => s.Style == CursorStyle.MacOS) is { } card)
            {
                await _cursor.ApplyStyleCommand.ExecuteAsync(card);
                if (_cursor.IsOn) Mark(ExperienceParts.Cursor);
            }
        }
        else if (O.Started.HasFlag(ExperienceParts.Cursor))
        {
            await RestoreCursorAsync();
        }

        // Por último: pode baixar componentes. O vidro que o usuário já usava fica como ele deixou.
        if (_glass.IsOn && !O.Started.HasFlag(ExperienceParts.Glass)) return;
        var before = Services.Settings.Current.Glass;
        var level = full ? GlassLevel.Intense : GlassLevel.Light;
        var wanted = before with { Level = level, Parts = [.. Enum.GetValues<GlassPart>()], Dock = before.Dock.Preset(TaskbarMode.Dock, level) };
        if (_glass.IsOn)
        {
            await _glass.ChangeAsync(wanted);
            return;
        }

        Services.Glass.Save(wanted);
        await _glass.TurnOnAsync();
        if (_glass.IsOn) Mark(ExperienceParts.Glass);
        else Services.Glass.Save(before);
    }

    private async Task StopPartsAsync()
    {
        if (O.Started.HasFlag(ExperienceParts.Widgets))
        {
            Services.Widgets.SetEnabled(false);
            Unmark(ExperienceParts.Widgets);
        }

        if (O.Started.HasFlag(ExperienceParts.Cursor)) await RestoreCursorAsync();
        if (!O.Started.HasFlag(ExperienceParts.Glass)) return;
        if (_glass.IsOn) await _glass.TurnOffAsync();
        if (!_glass.IsOn) Unmark(ExperienceParts.Glass);
    }

    private async Task RestoreCursorAsync()
    {
        _cursor.RefreshCondition();
        if (_cursor.IsOn) await _cursor.Restore();
        if (!_cursor.IsOn) Unmark(ExperienceParts.Cursor);
    }

    private void Mark(ExperienceParts part) => Set(e => e with { Started = e.Started | part });
    private void Unmark(ExperienceParts part) => Set(e => e with { Started = e.Started & ~part });

    private bool Simulated()
    {
        if (!Services.Settings.Current.SimulationMode) return false;
        Ui.Notify("Modo de simulação: a aparência não foi alterada.");
        return true;
    }

    // ---- Testar

    [RelayCommand] private void TryCenter() => Services.Experience.OpenControlCenter();
    [RelayCommand] private void TrySpotlight() => Services.Experience.OpenSpotlight();

    // ---- Temas salvos

    [RelayCommand]
    private void SaveTheme()
    {
        if (ThemeName.Trim().Length == 0)
        {
            Ui.Notify("Dê um nome ao tema.");
            return;
        }

        Keep(Capture(ThemeName));
        ThemeName = "";
    }

    [RelayCommand] private void DeleteTheme(ExperienceTheme theme) => Set(e => e with { Saved = [.. e.Saved.Where(t => t.Name != theme.Name)] });

    [RelayCommand]
    private void ExportTheme(ExperienceTheme theme)
    {
        var name = string.Concat(theme.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        if (Ui.PickSaveFile("Exportar tema", name + ".t9tema", ThemeFilter) is not { } file) return;
        try
        {
            File.WriteAllText(file, theme.ToJson());
            Ui.Notify("Tema exportado.", NoticeKind.Success);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Notify("Não foi possível gravar neste local.", NoticeKind.Error);
        }
    }

    [RelayCommand]
    private void ImportTheme()
    {
        if (Ui.PickOpenFile("Importar tema", ThemeFilter) is { } file) Import(file);
    }

    internal void Import(string file)
    {
        try
        {
            var theme = new FileInfo(file).Length <= ExperienceTheme.MaximumBytes ? ExperienceTheme.Parse(File.ReadAllText(file)) : null;
            if (theme is null) Ui.Notify("Este arquivo não é um tema do T9Boost.", NoticeKind.Warning);
            else Keep(theme);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Ui.Notify("Não foi possível ler o arquivo.", NoticeKind.Error);
        }
    }

    [RelayCommand]
    private async Task ApplyTheme(ExperienceTheme theme)
    {
        if (Simulated()) return;
        Set(e => e with { Profile = theme.Profile, Surface = theme.Surface, MenuBar = theme.MenuBar, Corners = theme.Corners });
        Services.Experience.SetEnabled(true);
        Services.Widgets.Save(d => theme.WidgetLooks.Aggregate(d, (now, w) => now.With(w.Kind, _ => w.Look)));
        if (theme.Widgets && !_widgets.IsOn)
        {
            _widgets.TurnOn();
            if (_widgets.IsOn) Mark(ExperienceParts.Widgets);
        }

        if (theme.Cursor)
        {
            _cursor.RefreshCondition();
            var own = _cursor.IsOn;
            await _cursor.ApplyAsync(new() { Style = theme.CursorStyle, Size = theme.CursorSize });
            if (!own && _cursor.IsOn) Mark(ExperienceParts.Cursor);
        }

        if (theme.Glass && theme.GlassParts.Count > 0)
        {
            var before = Services.Settings.Current.Glass;
            var wanted = before with { Level = theme.GlassLevel, Parts = theme.GlassParts, Dock = theme.Dock };
            if (_glass.IsOn)
            {
                await _glass.ChangeAsync(wanted);
            }
            else
            {
                Services.Glass.Save(wanted);
                await _glass.TurnOnAsync();
                if (_glass.IsOn) Mark(ExperienceParts.Glass);
                else Services.Glass.Save(before);
            }
        }

        Ui.Notify($"Tema {theme.Name} aplicado.", NoticeKind.Success);
    }

    private void Keep(ExperienceTheme theme)
    {
        theme = theme.Normalize();
        var others = O.Saved.Where(t => !t.Name.Equals(theme.Name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (others.Count >= ExperienceTheme.MaximumSaved)
        {
            Ui.Notify($"Cabem {ExperienceTheme.MaximumSaved} temas. Exclua um para guardar outro.", NoticeKind.Warning);
            return;
        }

        Set(e => e with { Saved = [.. others.Append(theme)] });
        Ui.Notify($"Tema {theme.Name} guardado.", NoticeKind.Success);
    }

    internal ExperienceTheme Capture(string name)
    {
        var settings = Services.Settings.Current;
        return new()
        {
            Name = name, Profile = O.Profile, Surface = O.Surface, MenuBar = O.MenuBar, Corners = O.Corners,
            Glass = settings.Glass.Enabled, GlassLevel = settings.Glass.Level, GlassParts = settings.Glass.Parts, Dock = settings.Glass.Dock,
            Widgets = settings.Desktop.Enabled, WidgetLooks = [.. Enum.GetValues<WidgetKind>().Select(k => new WidgetEntry(k, settings.Desktop.Of(k)))],
            // Cursores importados são arquivos deste computador: só um estilo da biblioteca acompanha o tema.
            Cursor = settings.Cursor.Style != CursorStyle.Windows, CursorStyle = settings.Cursor.Style, CursorSize = settings.Cursor.Size,
        };
    }

    // ---- Gravação

    private void Set(Func<ExperienceSettings, ExperienceSettings> change)
    {
        Services.Experience.Save(change);
        Refresh();
    }

    private void SetSurface(Func<SurfaceSettings, SurfaceSettings> change) => Set(e => e with { Surface = change(e.Surface) });
    private void SetBar(Func<MenuBarSettings, MenuBarSettings> change) => Set(e => e with { MenuBar = change(e.MenuBar) });
    private void SetSearch(Func<SpotlightSettings, SpotlightSettings> change) => Set(e => e with { Spotlight = change(e.Spotlight) });
    private void SetCorners(Func<HotCornerSettings, HotCornerSettings> change) => Set(e => e with { Corners = change(e.Corners) });

    private string Note(bool enabled, string hotkey, bool registered) => hotkey.Length == 0 ? "Sem atalho. Clique no campo e pressione a combinação."
        : !IsOn || !enabled || registered || Services.Experience.IsHeldByGame ? "Clique no campo e pressione outra combinação para trocar." : "Outro programa já usa esta combinação. Escolha outra.";

    private static string NameOf(CornerAction action) => Actions.First(a => a.Action == action).Name;
    private static CornerAction ActionOf(string name) => Actions.FirstOrDefault(a => a.Name == name).Action;
}
