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
    [ObservableProperty] private IReadOnlyList<IconSample> _icons = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOn)), NotifyPropertyChangedFor(nameof(HasOthers)), NotifyPropertyChangedFor(nameof(LacksFolders)), NotifyPropertyChangedFor(nameof(StatusText)), NotifyPropertyChangedFor(nameof(StatusColor))]
    private IconCondition _condition;

    /// <summary>A pasta amarela comum depende do Windows Glass: a página diz quando ela ficou de fora.</summary>
    public bool LacksFolders => IsOn && !Services.IconSwitch.HasFolders;

    public string FoldersNote => Services.IconSwitch.FoldersNote;

    public bool IsOn => Condition != IconCondition.Original;
    public bool HasOthers => Condition == IconCondition.ChangedOutside;
    public string StatusText => Condition switch { IconCondition.Applied => "Trocados", IconCondition.ChangedOutside => "Trocados em parte", _ => "Originais" };
    public string StatusColor => Condition switch { IconCondition.Applied => "Good", IconCondition.ChangedOutside => "Warn", _ => "Muted" };

    public override void OnShown()
    {
        Refresh();
        if (Icons.Count == 0) _ = LoadAsync();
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

    private async Task LoadAsync() => Icons = await Task.Run(() => IconCatalog.Icons.Select(i => new IconSample(i.Name, Picture(i.Icon))).ToList());

    /// <summary>A imagem do tamanho mais próximo do que a página mostra em telas com escala.</summary>
    private static BitmapFrame Picture(string icon)
    {
        using var source = AppServices.OpenIcon(icon);
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        copy.Position = 0;
        var frame = BitmapDecoder.Create(copy, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Where(f => f.PixelWidth >= 128).MinBy(f => f.PixelWidth)!;
        frame.Freeze();
        return frame;
    }
}
