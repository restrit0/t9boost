using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using T9Boost.App.Services;
using T9Boost.Core.Icons;

namespace T9Boost.App.ViewModels;

public sealed record IconSample(string Name, ImageSource Image);

/// <summary>Troca e devolve todos os ícones do Windows com um clique. A amostra vem dos mesmos arquivos que o Windows vai mostrar.</summary>
public sealed partial class IconsViewModel(AppServices services, IUserInterface ui) : PageViewModel(services, ui)
{
    private bool _shown;
    [ObservableProperty] private IReadOnlyList<IconSample> _icons = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOn)), NotifyPropertyChangedFor(nameof(HasOthers)), NotifyPropertyChangedFor(nameof(LacksFolders)), NotifyPropertyChangedFor(nameof(StatusText)), NotifyPropertyChangedFor(nameof(StatusColor))]
    private IconCondition _condition;

    /// <summary>As pastas dependem do Windows Glass: a página diz quando elas ficaram de fora.</summary>
    public bool LacksFolders => IsOn && !Services.IconSwitch.HasFolders;

    public string FoldersNote => Services.IconSwitch.FoldersNote;

    public bool IsOn => Condition != IconCondition.Original;
    public bool HasOthers => Condition == IconCondition.ChangedOutside;
    public string StatusText => Condition switch { IconCondition.Applied => "Trocados", IconCondition.ChangedOutside => "Trocados em parte", _ => "Originais" };
    public string StatusColor => Condition switch { IconCondition.Applied => "Good", IconCondition.ChangedOutside => "Warn", _ => "Muted" };

    public override void OnShown()
    {
        _shown = true;
        Refresh();
        if (Icons.Count == 0) _ = LoadAsync();
    }

    /// <summary>As amostras só ocupam memória enquanto a aba está na tela.</summary>
    public override void OnHidden()
    {
        _shown = false;
        Icons = [];
    }

    public void Refresh()
    {
        Condition = Services.Icons.Read();
        OnPropertyChanged(nameof(LacksFolders));
        OnPropertyChanged(nameof(FoldersNote));
    }

    [RelayCommand] private Task Toggle() => IsOn ? RestoreAsync() : Apply();

    [RelayCommand]
    private async Task Apply()
    {
        if (IsSimulation()) return;
        if (await RunAsync("Trocando os ícones...", async token =>
        {
            using var progress = new UiProgress<string>(text => ProgressText = text);
            await Services.IconSwitch.ApplyAsync(progress, token);
        }))
        {
            Services.Journal.RecordAdjustment("Ícones do Windows trocados", "Estilo macOS.");
            Ui.Notify("Ícones trocados. Eles continuam depois de reiniciar o PC.", NoticeKind.Success);
        }

        Refresh();
    }

    public async Task RestoreAsync()
    {
        if (IsSimulation()) return;
        if (await RunAsync("Restaurando os ícones originais...", async _ =>
        {
            using var progress = new UiProgress<string>(text => ProgressText = text);
            await Services.IconSwitch.RestoreAsync(progress);
        })) Ui.Notify("Ícones originais restaurados.", NoticeKind.Success);
        Refresh();
    }

    private bool IsSimulation()
    {
        if (!Services.Settings.Current.SimulationMode) return false;
        Ui.Notify("Modo de simulação: os ícones não foram alterados.");
        return true;
    }

    private async Task LoadAsync()
    {
        // 128 pontos: o dobro do que a página mostra, para telas com escala.
        var samples = await Task.Run(() => IconCatalog.Icons.Select(i => new IconSample(i.Name, Picture(i.Icon, 128))).ToList());
        if (_shown) Icons = samples;
    }

    internal static BitmapFrame Picture(string icon, int size)
    {
        using var source = AppServices.OpenIcon(icon);
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        using var single = new MemoryStream(IconLibrary.Single(copy.ToArray(), size));
        var frame = BitmapFrame.Create(single, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}
