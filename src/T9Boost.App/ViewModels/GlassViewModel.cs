using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Windows;
using T9Boost.Windows.Glass;

namespace T9Boost.App.ViewModels;

public sealed partial class GlassPartRow(GlassPart part) : ObservableObject
{
    public GlassPart Part { get; } = part;

    public string Name => NameOf(Part);

    public string Note { get; } = part switch
    {
        GlassPart.Explorer => "Documentos, Downloads e as outras pastas, com a janela inteira. Acompanha a opacidade e o desfoque da barra.",
        GlassPart.StartMenu => "Também a pesquisa do Windows.",
        GlassPart.QuickSettings => "O painel de volume, Wi-Fi e Bluetooth.",
        GlassPart.Notifications => "Notificações e calendário.",
        GlassPart.ContextMenus => "Os menus do Explorador em \"Mostrar mais opções\". O menu novo do Windows 11 já é translúcido.",
        _ => "",
    };

    [ObservableProperty] private bool _isOn;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText)), NotifyPropertyChangedFor(nameof(StatusColor)), NotifyPropertyChangedFor(nameof(CanChange))]
    private GlassPartStatus _status;

    public bool CanChange => Status != GlassPartStatus.UserOwned;

    public string StatusText => Status switch
    {
        GlassPartStatus.Applied => "Aplicado",
        GlassPartStatus.WhenOpened => "Aparece ao abrir",
        GlassPartStatus.Failed => "Sem confirmação do Windows",
        GlassPartStatus.Incompatible => "Desligado depois de uma falha",
        GlassPartStatus.UserOwned => "Já personalizado por você no Windhawk",
        _ => "",
    };

    public string StatusColor => Status switch { GlassPartStatus.Applied => "Good", GlassPartStatus.Failed or GlassPartStatus.Incompatible => "Warn", _ => "Muted" };

    public static string NameOf(GlassPart part) => part switch
    {
        GlassPart.Explorer => "Explorador de Arquivos", GlassPart.Taskbar => "Barra de tarefas", GlassPart.StartMenu => "Menu Iniciar",
        GlassPart.Notifications => "Central de notificações", GlassPart.QuickSettings => "Configurações rápidas", _ => "Menus de contexto",
    };

    /// <summary>Devolve o interruptor à posição real quando a mudança não foi aceita.</summary>
    public void Refresh() => OnPropertyChanged(nameof(IsOn));
}

public sealed partial class GlassViewModel : PageViewModel
{
    private const string Original = "Original";
    private bool _shown;

    public GlassViewModel(AppServices services, IUserInterface ui) : base(services, ui)
    {
        Rows = [.. Enum.GetValues<GlassPart>().Select(p => new GlassPartRow(p))];
        Show(new(GlassCondition.Off, GlassHostKind.None, new Dictionary<GlassPart, GlassPartStatus>()));
    }

    public IReadOnlyList<GlassPartRow> Rows { get; }

    /// <summary>Ajustes da barra ainda não aplicados. A prévia acompanha na hora; o Windows só muda em "Aplicar".</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDockChanges))] private DockSettings _dock = new();

    /// <summary>Altura e tamanho dos ícones dependem de um módulo próprio, que pode não servir a esta versão do Windows.</summary>
    [ObservableProperty] private string _dockSizeNote = "";
    [ObservableProperty] private string _dockZoomNote = "";
    [ObservableProperty] private bool _hasTaskbar;

    /// <summary>A barra fica como o Windows a desenha: ela sai dos componentes do Glass.</summary>
    private bool _original;

    public bool HasDockChanges => _original == Services.Settings.Current.Glass.Parts.Contains(GlassPart.Taskbar) || (!_original && Dock.Normalize() != Services.Settings.Current.Glass.Dock.Normalize());
    public string BarMode => _original ? Original : Dock.Mode.ToString();
    public bool IsBarStyled => !_original;
    public bool CanFloat => !_original && !DockSettings.IsAlwaysFloating(Dock.Mode);
    public bool IsFloating { get => Dock.Enabled; set => Edit(Dock with { Enabled = value }); }
    public string BarNote => _original ? "Sem nenhuma mudança: a barra fica como o Windows a desenha." : Dock.Mode switch
    {
        TaskbarMode.Dock => "Flutuante e centralizada, com vidro. Cresce conforme os aplicativos.",
        TaskbarMode.DarkDock => "Flutuante, escura e lisa, também com o Windows no tema claro.",
        TaskbarMode.IconsOnly => "Só os ícones, no centro, sem fundo e sem os botões do Windows.",
        TaskbarMode.Transparent => "Sem fundo. O papel de parede aparece inteiro atrás dos ícones.",
        _ => "De ponta a ponta, com o fundo desfocado.",
    };

    public string LegibilityNote => !_original && Dock.Opacity < 30 ? "Com pouco fundo, a leitura do relógio e dos nomes nas pastas depende do que estiver atrás." : "";
    /// <summary>As pastas usam o fundo da barra sempre que as duas estão entre os componentes.</summary>
    private bool FoldersFollow => !_original && Parts.Contains(GlassPart.Explorer);
    public string FolderNote => Parts.Contains(GlassPart.Explorer) ? "O estilo, a opacidade e o desfoque valem também para o painel flutuante e para as janelas de pastas, como Documentos e Downloads. Precisa do T9Boost aberto ou na bandeja."
        : "O painel flutuante acompanha a barra. Para as janelas de pastas também acompanharem, ligue Explorador de Arquivos em Componentes.";
    public bool HideSearch { get => Hides(TaskbarItems.Search); set => Hide(TaskbarItems.Search, value); }
    public bool HideTaskView { get => Hides(TaskbarItems.TaskView); set => Hide(TaskbarItems.TaskView, value); }
    public bool HideWidgetsButton { get => Hides(TaskbarItems.Widgets); set => Hide(TaskbarItems.Widgets, value); }
    public bool HideShowDesktop { get => Hides(TaskbarItems.ShowDesktop); set => Hide(TaskbarItems.ShowDesktop, value); }
    public double DockSide { get => Dock.Side; set => Edit(Dock with { Side = (int)value }); }
    public double DockPadding { get => Dock.Padding; set => Edit(Dock with { Padding = (int)value }); }
    public double DockHeight { get => Dock.Height; set => Edit(Dock with { Height = (int)value }); }
    public double DockIcon { get => Dock.IconSize; set => Edit(Dock with { IconSize = (int)value }); }
    public double DockSpacing { get => Dock.Spacing; set => Edit(Dock with { Spacing = (int)value }); }
    public double DockOpacity { get => Dock.Opacity; set => Edit(Dock with { Opacity = (int)value }); }
    public double DockBlur { get => Dock.Blur; set => Edit(Dock with { Blur = (int)value }); }
    public double DockRadius { get => Dock.Radius; set => Edit(Dock with { Radius = (int)value }); }
    public double DockBottom { get => Dock.Bottom; set => Edit(Dock with { Bottom = (int)value }); }
    public double DockZoom { get => Dock.Zoom; set => Edit(Dock with { Zoom = (int)value }); }
    public string ZoomText => Dock.Zoom == 0 ? "Não" : $"+{Dock.Zoom}%";
    public string ZoomNote => DockStyles.Scale(Dock.Normalize(), Dock.Enabled) is var scale && scale < 100 + Dock.Zoom
        ? $"Os ícones saltam da barra quando o mouse passa. Com o espaço atual entre eles, crescem até {scale - 100}%, para um não cobrir o outro." : "Os ícones saltam da barra quando o mouse passa, por cima do que estiver aberto.";
    public double DockGap { get => Dock.TrayGap; set => Edit(Dock with { TrayGap = (int)value }); }

    [ObservableProperty] private GlassLevel _level;
    [ObservableProperty] private IReadOnlyList<GlassPart> _parts = [];
    /// <summary>O que a prévia desenha, já com a escolha da barra ainda não aplicada.</summary>
    [ObservableProperty] private IReadOnlyList<GlassPart> _previewParts = [];
    [ObservableProperty] private bool _isDark = true;
    [ObservableProperty] private string _levelNote = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOn)), NotifyPropertyChangedFor(nameof(StatusText)), NotifyPropertyChangedFor(nameof(StatusColor))]
    private GlassCondition _condition;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSuspend)), NotifyPropertyChangedFor(nameof(SuspendNote)), NotifyPropertyChangedFor(nameof(HostNote))]
    private GlassHostKind _host;

    [ObservableProperty] private bool _canRemove;

    /// <summary>Algo que o usuário pediu não está na tela, e ele pode religar com um clique.</summary>
    [ObservableProperty] private bool _needsRepair;

    public bool IsOn => Condition != GlassCondition.Off;

    public string StatusText => Condition switch
    {
        GlassCondition.Active => "Ativado", GlassCondition.Suspended => "Suspenso durante o jogo", GlassCondition.Interrupted => "Ligado, mas sem efeito agora", _ => "Desativado",
    };

    public string StatusColor => Condition switch { GlassCondition.Active => "Good", GlassCondition.Suspended => "Accent", GlassCondition.Interrupted => "Warn", _ => "Muted" };

    public bool CanSuspend => Host != GlassHostKind.Installed;

    public bool SuspendInGames
    {
        get => Services.Settings.Current.Glass.SuspendInGames;
        set
        {
            Services.Glass.Save(Services.Settings.Current.Glass with { SuspendInGames = value });
            OnPropertyChanged();
        }
    }

    public string SuspendNote => CanSuspend ? "Desliga os efeitos quando um jogo abre e religa quando ele fecha. Precisa do T9Boost aberto ou na bandeja."
        : "Indisponível com o Windhawk que você instalou: cada mudança nele pede administrador, o que tiraria o jogo da tela.";

    public string HostNote => Host switch
    {
        GlassHostKind.Installed => "Usa o Windhawk que você já tinha instalado. Os seus módulos não são alterados, e o Windows pede administrador a cada mudança.",
        GlassHostKind.Portable => "Usa o Windhawk portátil que você já tem aberto. Os seus módulos não são alterados.",
        _ => $"Feito com o Windhawk {GlassCatalog.WindhawkVersion}, gratuito e de código aberto. Ele atua somente na interface do Windows, nunca em jogos.",
    };

    public override void OnShown()
    {
        _shown = true;
        Services.Glass.Changed += OnChanged;
        _ = ReloadAsync();
    }

    public override void OnHidden()
    {
        _shown = false;
        Services.Glass.Changed -= OnChanged;
        Services.PanelGlass.Preview(null);
    }

    [RelayCommand]
    private async Task Toggle()
    {
        if (IsOn) await TurnOffAsync();
        else await TurnOnAsync();
    }

    [RelayCommand]
    private Task Restore() => TurnOffAsync();

    /// <summary>Nos modos de vidro, a intensidade também define a opacidade e o desfoque da barra, que depois podem ser ajustados à parte.</summary>
    [RelayCommand]
    private Task SetLevel(string level)
    {
        var chosen = Enum.Parse<GlassLevel>(level);
        var current = Services.Settings.Current.Glass;
        return ChangeAsync(current with { Level = chosen, Dock = current.Dock.Normalize().Mode is TaskbarMode.Dock or TaskbarMode.Glass ? GlassPlan.WithStrength(current.Dock, chosen) : current.Dock });
    }

    [RelayCommand]
    private void SetBarMode(string mode)
    {
        _original = mode == Original;
        // Escolher de novo o mesmo modo não desfaz o que já foi ajustado nele.
        Edit(_original || Dock.Mode.ToString() == mode ? Dock : Dock.Preset(Enum.Parse<TaskbarMode>(mode), Level));
    }

    [RelayCommand] private void SetTray(string place) => Edit(Dock with { Tray = Enum.Parse<TrayPlacement>(place) });
    [RelayCommand] private void ResetDock() => Edit(new DockSettings().Preset(Dock.Mode, Level));
    [RelayCommand] private void DiscardDock() => ShowDock(Services.Settings.Current.Glass);

    [RelayCommand]
    private async Task ApplyDock()
    {
        var current = Services.Settings.Current.Glass;
        var parts = current.Parts.Where(p => p != GlassPart.Taskbar);
        var wanted = current with { Dock = Dock.Normalize(), Parts = [.. (_original ? parts : parts.Append(GlassPart.Taskbar)).Order()] };
        if (wanted.Parts.Count == 0)
        {
            Ui.Notify("A barra é o único componente ligado. Para voltar ao original, desative o Windows Glass.");
            return;
        }

        if (!_original) Services.Glass.Manager.Retry(GlassPart.Taskbar);
        if (IsOn)
        {
            await ChangeAsync(wanted);
            return;
        }

        Services.Glass.Save(wanted);
        if (_original) await ReloadAsync();
        else await TurnOnAsync();
        OnPropertyChanged(nameof(HasDockChanges));
    }

    private bool Hides(TaskbarItems item) => Dock.Hidden.HasFlag(item);
    private void Hide(TaskbarItems item, bool hide) => Edit(Dock with { Hidden = hide ? Dock.Hidden | item : Dock.Hidden & ~item });

    private void ShowDock(GlassSettings settings)
    {
        _original = !settings.Parts.Contains(GlassPart.Taskbar);
        Edit(settings.Dock.Normalize());
    }

    private void ShowLevelNote() => LevelNote = Level switch
    {
        GlassLevel.Light => "Transparência moderada e quase sem desfoque." + (FoldersFollow ? "" : " O Explorador recebe as cores do papel de parede, sem desfoque ao vivo."),
        GlassLevel.Balanced => "Mais transparência, com desfoque moderado do que está atrás." + (FoldersFollow || IsDark ? "" : " No tema claro, o Explorador usa as cores do papel de parede, para os textos continuarem legíveis."),
        _ => $"Mais transparente, com desfoque evidente. Com uma janela {(IsDark ? "branca" : "escura")} atrás, os textos perdem contraste.",
    };

    private void Edit(DockSettings next)
    {
        Dock = next with { IconSize = Math.Min(next.IconSize, next.Height - 12), Radius = Math.Min(next.Radius, next.Height / 2) };
        foreach (var name in new[]
        {
            nameof(HasDockChanges), nameof(BarMode), nameof(IsBarStyled), nameof(CanFloat), nameof(IsFloating), nameof(BarNote), nameof(FolderNote), nameof(LegibilityNote), nameof(HideSearch), nameof(HideTaskView), nameof(HideWidgetsButton), nameof(HideShowDesktop),
            nameof(DockHeight), nameof(DockIcon), nameof(DockSpacing), nameof(DockOpacity), nameof(DockBlur), nameof(DockRadius), nameof(DockBottom), nameof(DockGap), nameof(DockSide), nameof(DockPadding), nameof(DockZoom), nameof(ZoomText), nameof(ZoomNote),
        }) OnPropertyChanged(name);
        ShowLevelNote();
        PreviewParts = _original ? [.. Parts.Where(p => p != GlassPart.Taskbar)] : [.. Parts.Append(GlassPart.Taskbar).Distinct()];
        // O painel é uma janela do T9Boost: acompanha cada ajuste na hora, antes mesmo de "Aplicar" mudar o Windows.
        Services.PanelGlass.Preview(_shown && IsOn && HasDockChanges ? Services.Settings.Current.Glass with { Dock = Dock.Normalize(), Parts = PreviewParts } : null);
    }

    /// <summary>Religa agora tudo o que uma falha desligou.</summary>
    [RelayCommand]
    private async Task Repair()
    {
        if (Blocked()) return;
        Services.Glass.Manager.RetryAll();
        await ChangeAsync(Services.Settings.Current.Glass);
    }

    [RelayCommand]
    private async Task TogglePart(GlassPartRow row)
    {
        var current = Services.Settings.Current.Glass;
        var parts = current.Parts.Contains(row.Part) ? current.Parts.Where(p => p != row.Part).ToList() : [.. current.Parts.Append(row.Part).Order()];
        if (parts.Count == 0 && IsOn)
        {
            Ui.Notify("É o último componente ligado. Para tirar todos, desative o Windows Glass.");
            row.Refresh();
            return;
        }

        if (parts.Contains(row.Part)) Services.Glass.Manager.Retry(row.Part);
        await ChangeAsync(current with { Parts = parts });
        row.Refresh();
    }

    [RelayCommand]
    private async Task Remove()
    {
        if (!await Ui.ConfirmAsync(new("Remover os componentes do Windows Glass?", "O Windows volta à aparência original, e o Windhawk que o T9Boost baixou é apagado. Para usar de novo, ele será baixado outra vez.", [], "Remover",
                Footnote: "Um Windhawk que você mesmo instalou, e os módulos dele, não são tocados."))) return;
        await RunAsync("Removendo os componentes...", async _ =>
        {
            var clean = await Services.Glass.RemoveAsync();
            Ui.Notify(clean ? "Componentes removidos. Aparência original restaurada." : "Aparência original restaurada. Alguns arquivos ainda estão em uso pelo Windows e serão apagados na próxima vez que o T9Boost abrir.", NoticeKind.Success);
        });
        await ReloadAsync();
    }

    [RelayCommand] private void OpenProject() => _ = Shell.OpenTool("https://windhawk.net/");

    internal async Task TurnOnAsync()
    {
        if (Blocked()) return;
        var wanted = Services.Settings.Current.Glass;
        GlassHostKind kind;
        try
        {
            kind = Services.Glass.Manager.FindHost().Kind;
        }
        catch (GlassException e)
        {
            Ui.Notify(e.Message, NoticeKind.Warning);
            return;
        }

        if (wanted.Parts.Count == 0)
        {
            Ui.Notify("Escolha pelo menos um componente.");
            return;
        }

        if (kind != GlassHostKind.Own || !Services.Glass.Manager.HasOwnComponents)
        {
            var point = new DialogOption("Criar também um ponto de restauração do Windows", false, "O Windows pede administrador e pode levar um minuto.", "Opcional: o próprio T9Boost guarda como tudo estava e desfaz quando você quiser.", offIsDanger: false);
            var request = kind == GlassHostKind.Own
                ? new DialogRequest("Ativar o Windows Glass?", "O T9Boost vai baixar o Windhawk, um programa gratuito e de código aberto que muda a aparência do Windows.",
                    [new("Origem", "GitHub e site oficial do Windhawk"), new("Primeira vez", "Pode levar alguns minutos"), new("Versão", GlassCatalog.WindhawkVersion), new("Espaço no final", "Cerca de 50 MB"), new("Espaço livre durante a instalação", Format.Bytes(GlassCatalog.SpaceNeeded)), new("Administrador", "Não precisa")],
                    "Baixar e ativar", Footnote: "O efeito atua só no Explorador, no Menu Iniciar, na pesquisa e na central de notificações, nunca em jogos. Ainda assim, ele entra nesses processos do Windows: se o anticheat que você usa for restritivo, mantenha a suspensão durante jogos ligada.", Option: point)
                : new DialogRequest("Usar o Windhawk que você já tem?", "O T9Boost vai acrescentar os efeitos escolhidos ao seu Windhawk, sem reinstalar nada.",
                    [new("Seus módulos", "Não são alterados"), new("Administrador", kind == GlassHostKind.Installed ? "Pedido a cada mudança" : "Não precisa")], "Ativar", Option: point);
            if (!await Ui.ConfirmAsync(request)) return;
            if (point.IsOn && !await CreateRestorePointAsync()) return;
        }

        await ApplyAsync(wanted, "Windows Glass ativado.");
    }

    private async Task<bool> CreateRestorePointAsync()
    {
        RestorePointResult? result = null;
        await RunAsync("Criando o ponto de restauração...", async cancellation =>
        {
            var messages = await Services.Elevated.RunAsync(ElevatedOperation.RestorePoint, [], simulate: false, null, cancellation);
            result = messages.Select(m => m.RestorePoint).FirstOrDefault(r => r is not null);
        });
        if (result is RestorePointResult.Created or RestorePointResult.AlreadyRecent) return true;
        return await Ui.ConfirmAsync(new("Continuar sem o ponto de restauração?", "O Windows não criou o ponto. O mais comum é a Proteção do Sistema estar desligada neste computador.", [], "Continuar",
            Footnote: "O T9Boost guarda como tudo estava e desfaz as próprias mudanças do mesmo jeito."));
    }

    internal async Task TurnOffAsync()
    {
        if (Services.Settings.Current.SimulationMode)
        {
            Ui.Notify("Modo de simulação: a aparência não foi alterada.");
            return;
        }

        Services.PanelGlass.Preview(Services.Settings.Current.Glass with { Enabled = false });
        await RunAsync("Restaurando a aparência original...", async _ =>
        {
            await Services.Glass.DisableAsync();
            Ui.Notify("Aparência original restaurada.", NoticeKind.Success);
        });
        await ReloadAsync();
    }

    private async Task ChangeAsync(GlassSettings wanted)
    {
        if (!IsOn || Services.Glass.HeldByGame)
        {
            Services.Glass.Save(wanted);
            if (IsOn) Ui.Notify("Será aplicado quando o jogo fechar.");
        }
        else if (!Blocked())
        {
            await ApplyAsync(wanted, "Efeito atualizado.");
            return;
        }

        await ReloadAsync();
    }

    private async Task ApplyAsync(GlassSettings wanted, string success)
    {
        if (IsOn) Services.PanelGlass.Preview(wanted); // Se o Windows não confirmar, a leitura abaixo devolve o que está em vigor.
        await RunAsync("Aplicando os efeitos...", async cancellation =>
        {
            using var progress = new UiProgress<string>(text => ProgressText = text);
            var reading = await Task.Run(() => Services.Glass.ApplyAsync(wanted, progress, cancellation), cancellation);
            if (reading.Unavailable.Count == 0) Ui.Notify(success, NoticeKind.Success);
            else Ui.Notify($"{success} Indisponível nesta versão do Windows: {string.Join(", ", reading.Unavailable.Select(GlassPartRow.NameOf))}.", NoticeKind.Warning);
        });
        await ReloadAsync();
    }

    private bool Blocked()
    {
        if (Services.Settings.Current.SimulationMode)
        {
            Ui.Notify("Modo de simulação: a aparência não foi alterada.");
            return true;
        }

        if (Services.Guard.RunningGame is not { } game || !Services.Settings.Current.Glass.SuspendInGames) return false;
        Ui.Notify($"Feche {game} para mudar a aparência. Nada é alterado na tela durante uma partida.");
        return true;
    }

    private void OnChanged() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_shown && IsIdle) _ = ReloadAsync();
    });

    private async Task ReloadAsync()
    {
        var settings = Services.Settings.Current.Glass;
        Show(await Task.Run(() => Services.Glass.Manager.Read(settings)));
    }

    private void Show(GlassReading reading)
    {
        var settings = Services.Settings.Current.Glass;
        (Level, Parts, IsDark, Condition, Host) = (settings.Level, settings.Parts, WindowsInterface.IsDark, reading.Condition, reading.Host);
        CanRemove = Services.Glass.Manager.HasOwnComponents;
        NeedsRepair = reading.Condition is GlassCondition.Active or GlassCondition.Interrupted && (reading.HasBlocked || !reading.IsWhole);
        foreach (var row in Rows)
        {
            row.Status = reading.Parts.GetValueOrDefault(row.Part);
            row.IsOn = settings.Parts.Contains(row.Part) && row.Status != GlassPartStatus.UserOwned;
        }

        HasTaskbar = reading.Parts.GetValueOrDefault(GlassPart.Taskbar) != GlassPartStatus.UserOwned;
        DockSizeNote = !settings.Dock.Normalize().Enabled ? "" : reading.DockSize switch
        {
            GlassPartStatus.Incompatible => "A altura e o tamanho dos ícones foram desligados depois de uma falha.",
            GlassPartStatus.UserOwned => "A altura e o tamanho dos ícones seguem o ajuste que você já fez no Windhawk.",
            GlassPartStatus.Failed when reading.Condition == GlassCondition.Active => "O Windows ainda não confirmou a altura e o tamanho dos ícones. Confira a internet e clique em Aplicar.",
            _ => "",
        };
        DockZoomNote = settings.Dock.Zoom == 0 ? "" : reading.Zoom switch
        {
            GlassPartStatus.Incompatible => "O zoom dos ícones foi desligado depois de uma falha.",
            GlassPartStatus.UserOwned => "O zoom dos ícones segue o ajuste que você já fez no Windhawk.",
            GlassPartStatus.Failed when reading.Condition == GlassCondition.Active => "O Windows ainda não confirmou o zoom dos ícones. Confira a internet e clique em Aplicar.",
            _ => "",
        };
        ShowDock(settings);
        OnPropertyChanged(nameof(Level)); // Os botões de nível voltam à escolha real quando uma mudança falha.
        OnPropertyChanged(nameof(SuspendInGames));
    }
}
