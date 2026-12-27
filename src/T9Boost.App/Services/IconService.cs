using T9Boost.Core.Icons;
using T9Boost.Core.Persistence;
using T9Boost.Windows;
using T9Boost.Windows.Icons;

namespace T9Boost.App.Services;

/// <summary>
/// Os ícones por inteiro: os que o Windows lê do registro e a pasta amarela comum, que só o Windows Glass alcança. As falhas são
/// <see cref="InvalidOperationException"/> ou <see cref="Windows.Glass.GlassException"/>, com o texto pronto.
/// </summary>
public sealed class IconService(IconManager icons, GlassService glass, SettingsStore settings, ActivityGuard guard)
{
    /// <summary>A pasta comum está trocada agora?</summary>
    public bool HasFolders => glass.HasFolderIcons;

    /// <summary>Por que a pasta comum não está trocada, em uma frase.</summary>
    public string FoldersNote => glass.Manager.State is not { Active: true } state ? "As pastas amarelas comuns só mudam com o Windows Glass ligado. Ative em Glass & Dock e elas trocam junto."
        : state.Host == Core.Glass.GlassHostKind.Installed ? "As pastas amarelas comuns ficaram como estavam: com o Windhawk instalado como programa, o T9Boost não as troca."
        : "As pastas amarelas comuns não puderam ser trocadas neste Windows. Volte aos originais e troque de novo para tentar outra vez.";

    public async Task ApplyAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        CheckMoment();
        await Task.Run(icons.Apply, cancellation).ConfigureAwait(false);
        settings.Update(s => s with { Glass = s.Glass with { FolderIcons = true } });
        await RefreshAsync(progress, cancellation).ConfigureAwait(false);
    }

    public async Task RestoreAsync(IProgress<string>? progress = null)
    {
        CheckMoment();
        await Task.Run(icons.Restore).ConfigureAwait(false);
        settings.Update(s => s with { Glass = s.Glass with { FolderIcons = false } });
        await RefreshAsync(progress, default).ConfigureAwait(false);
    }

    private async Task RefreshAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        try
        {
            if (settings.Current.Glass.Enabled && glass.Manager.State.Active && await glass.ApplyAndReloadAsync(settings.Current.Glass, progress, cancellation).ConfigureAwait(false)) return;
        }
        catch (Exception e) when (e is Windows.Glass.GlassException or OperationCanceledException or ElevationDeclinedException)
        {
            // Os outros já mudaram; a página mostra que a pasta comum ficou de fora. Sem isto, cada abertura do T9Boost tentaria de novo.
            Core.Common.LocalLog.Error("Ícone das pastas comuns.", e);
            settings.Update(s => s with { Glass = s.Glass with { FolderIcons = false } });
        }

        progress?.Report("Atualizando a barra e as pastas...");
        await ExplorerReload.RunAsync(folderPreviews: false).ConfigureAwait(false);
    }

    private void CheckMoment()
    {
        if (guard.RunningGame is { } game) throw new InvalidOperationException($"{game} está aberto. Feche o jogo para trocar os ícones: a barra do Windows recarrega por um instante.");
        if (ExplorerReload.IsCopying) throw new InvalidOperationException("O Explorador está copiando arquivos. Espere terminar e tente de novo.");
    }
}
