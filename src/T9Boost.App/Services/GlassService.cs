using System.IO;
using System.Net.Http;
using Microsoft.Win32;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;
using T9Boost.Windows.Glass;
using T9Boost.Windows.Icons;

namespace T9Boost.App.Services;

/// <summary>
/// Liga o Windows Glass ao restante do T9Boost: preferências, T9Recovery, jogos, tema do Windows e falhas do Explorador.
/// Não consulta nada em intervalos: reage a avisos do Windows e à detecção de jogos que já existe.
/// </summary>
public sealed class GlassService : IDisposable
{
    private const string ChangeTarget = "WindowsGlass";
    private readonly SettingsStore _settings;
    private readonly ChangeStore _changes;
    private readonly Journal _journal;
    private readonly ActivityGuard _guard;
    private readonly HttpClient _http = CreateHttpClient();
    private readonly GameSuspension _suspension = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(15));
    private readonly ExplorerCrashRule _crashes = new();
    private static readonly TimeSpan MinimumRetry = TimeSpan.FromMinutes(1);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _reacting = new(1, 1);
    private readonly Timer _games, _theme, _rewatch, _retry;
    private ExplorerWatch? _watch;
    private bool _started;

    public GlassService(AppPaths paths, SettingsStore settings, ChangeStore changes, Journal journal, ActivityGuard guard, ElevatedRunner elevated)
    {
        (_settings, _changes, _journal, _guard) = (settings, changes, journal, guard);
        Manager = CreateManager(paths, elevated, _http);
        _games = new(_ => _ = ReactAsync(FollowGameAsync));
        _theme = new(_ => _ = ReactAsync(FollowThemeAsync));
        _rewatch = new(_ => Watch());
        _retry = new(_ => _ = ReactAsync(RetryAsync));
    }

    public GlassManager Manager { get; }

    /// <summary>A situação pode ter mudado; as páginas abertas leem de novo.</summary>
    public event Action? Changed;

    public event Action<string, NoticeKind>? Announced;

    /// <summary>O Explorador recebe agora o desenho do T9Boost para a pasta comum?</summary>
    public bool HasFolderIcons => Manager.State is { Active: true } state && state.Created.Contains(GlassCatalog.FolderIcons.Id);

    private GlassSettings Settings => _settings.Current.Glass;

    /// <summary>Verdadeiro enquanto um jogo mantém os efeitos desligados. Mudar de ideia nesse momento só guarda a preferência.</summary>
    public bool HeldByGame => Manager.State.Suspended && _guard.RunningGame is not null;

    public static GlassManager CreateManager(AppPaths paths, ElevatedRunner elevated, HttpClient? http = null) =>
        new(Path.Combine(paths.DataDirectory, "Glass"), http ?? CreateHttpClient(), elevated, Environment.ProcessPath);

    /// <summary>Chamado uma vez, com a interface aberta, depois de saber se já há um jogo em andamento.</summary>
    public async Task StartAsync()
    {
        await _guard.Ready.WaitAsync(_stop.Token);
        _started = true;
        _guard.Changed += OnGame;
        SystemEvents.UserPreferenceChanged += OnPreference;
        if (Manager.State is { Active: false, Changing: false } && !Settings.Enabled) return;
        // Com um jogo aberto, nada na tela muda; o efeito volta quando ele fechar.
        if (_guard.RunningGame is null || !Settings.SuspendInGames) await ReactAsync(ResumeAsync);
        OnGame(_guard.RunningGame);
    }

    /// <returns>Verdadeiro quando o Explorador foi recarregado para mostrar ou esquecer a pasta trocada.</returns>
    public async Task<bool> ApplyAndReloadAsync(GlassSettings wanted, IProgress<string>? progress, CancellationToken cancellation)
    {
        var before = HasFolderIcons;
        await ApplyAsync(wanted, progress, cancellation);
        return before != HasFolderIcons;
    }

    /// <summary>Liga ou aplica as preferências atuais. A preferência só vale se o Windows confirmar.</summary>
    public async Task<GlassReading> ApplyAsync(GlassSettings wanted, IProgress<string>? progress, CancellationToken cancellation)
    {
        var enabling = !Manager.State.Active;
        var session = enabling ? _journal.BeginSession(OperationKind.Adjust, "Windows Glass ativado", false) : null;
        // Registrado antes de mudar: se algo interromper, o T9Recovery já tem como desfazer.
        var change = enabling && Registered() is null ? _changes.Add(ChangeKind.Glass, "Windows Glass", ChangeTarget, "Aparência original do Windows", wanted.Level.ToString()) : null;
        try
        {
            var folders = HasFolderIcons;
            var reading = await Manager.ApplyAsync(wanted, progress, cancellation);
            _settings.Update(s => s with { Glass = wanted with { Enabled = true } });
            if (session is not null) _journal.EndSession(session, reading.Unavailable.Count == 0 ? SessionStatus.Completed : SessionStatus.CompletedWithFailures, reading.Parts.Count(p => p.Value is GlassPartStatus.Applied or GlassPartStatus.WhenOpened), reading.Unavailable.Count, 0, 0, "Pode ser desfeito em Aparência ou no T9Recovery.");
            await ReloadAsync(folders, progress);
            return reading;
        }
        catch (Exception e)
        {
            if (session is not null) _journal.EndSession(session, e is OperationCanceledException ? SessionStatus.Cancelled : SessionStatus.Failed, 0, 1, 0, 0, e.Message);
            if (change is not null && Manager.State is { Active: false, Changing: false }) _changes.Forget(change.Id);
            throw;
        }
        finally
        {
            Settled();
        }
    }

    /// <summary>Guarda a preferência sem mexer na tela: usada com o efeito desligado ou durante um jogo.</summary>
    public void Save(GlassSettings wanted)
    {
        _settings.Update(s => s with { Glass = wanted });
        OnGame(_guard.RunningGame);
    }

    public async Task DisableAsync()
    {
        try
        {
            var folders = HasFolderIcons;
            await Manager.DisableAsync();
            Forget();
            await ReloadAsync(folders, null);
        }
        finally
        {
            Settled();
        }
    }

    public async Task<bool> RemoveAsync()
    {
        try
        {
            var folders = HasFolderIcons;
            var clean = await Manager.RemoveAsync();
            Forget();
            await ReloadAsync(folders, null);
            return clean;
        }
        finally
        {
            Settled();
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_started)
        {
            _guard.Changed -= OnGame;
            SystemEvents.UserPreferenceChanged -= OnPreference;
        }

        foreach (var timer in new[] { _games, _theme, _rewatch, _retry }) timer.Dispose();
        _watch?.Dispose();
        _http.Dispose();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("T9Boost");
        return client;
    }

    /// <summary>O Explorador guarda os desenhos das pastas: sem recarregar, continuaria mostrando os de antes.</summary>
    private async Task ReloadAsync(bool before, IProgress<string>? progress)
    {
        if (before == HasFolderIcons || _guard.RunningGame is not null) return;
        progress?.Report("Atualizando a barra e as pastas...");
        try
        {
            await ExplorerReload.RunAsync();
        }
        catch (InvalidOperationException e)
        {
            Announced?.Invoke(e.Message, NoticeKind.Warning);
        }
    }

    private SettingChange? Registered() => _changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Glass);

    private void Forget()
    {
        foreach (var change in _changes.Active().Where(c => c.Kind == ChangeKind.Glass)) _changes.MarkReverted(change.Id);
        _settings.Update(s => s with { Glass = s.Glass with { Enabled = false } });
    }

    private void Settled()
    {
        _crashes.Applied(DateTime.UtcNow);
        Watch();
        PlanRetry();
        Changed?.Invoke();
    }

    /// <summary>Marca uma única hora para religar o que falhou. Sem falha, nada fica marcado.</summary>
    private void PlanRetry()
    {
        if (_stop.IsCancellationRequested) return;
        var wait = Manager.RetryAtUtc is { } at ? at - DateTime.UtcNow : Timeout.InfiniteTimeSpan;
        _retry.Change(wait == Timeout.InfiniteTimeSpan ? wait : wait > MinimumRetry ? wait : MinimumRetry, Timeout.InfiniteTimeSpan);
    }

    private async Task RetryAsync()
    {
        // Durante um jogo nada muda na tela: quando ele fechar, a hora é marcada de novo.
        if (_guard.RunningGame is null) await ResumeAsync();
    }

    private async Task ResumeAsync()
    {
        try
        {
            var before = Manager.State;
            var reading = await Manager.ResumeAsync(Settings, _stop.Token);
            if (before.Suspended && reading.Condition == GlassCondition.Active) Announced?.Invoke("Efeitos visuais restaurados.", NoticeKind.Success);
            if (reading.HasBlocked && before.Blocked.Count == 0) Announced?.Invoke("O Windows não confirmou parte do Windows Glass. O T9Boost vai tentar de novo sozinho.", NoticeKind.Warning);
            else if (before.Blocked.Count > 0 && reading.IsWhole && !reading.HasBlocked) Announced?.Invoke("Os efeitos da barra e das pastas voltaram.", NoticeKind.Success);
        }
        catch (GlassException e)
        {
            if (!Manager.State.Active) Forget();
            Announced?.Invoke(e.Message, NoticeKind.Warning);
        }
        finally
        {
            Settled();
        }
    }

    private void OnGame(string? game)
    {
        if (!_started || _stop.IsCancellationRequested) return;
        _games.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        if (game is null) PlanRetry();
    }

    private async Task FollowGameAsync()
    {
        var state = Manager.State;
        var playing = _guard.RunningGame is not null && Settings is { Enabled: true, SuspendInGames: true };
        // Ligado de novo pelo usuário ou suspenso por uma execução anterior: a regra parte do que é real.
        if (_suspension.IsSuspended != state.Suspended && !playing && !state.Suspended) _suspension.Reset();
        if (_suspension.Observe(playing, DateTime.UtcNow) is not { } left)
        {
            if (!playing && state.Suspended) await ResumeAsync();
            return;
        }

        if (left > TimeSpan.Zero)
        {
            _games.Change(left + TimeSpan.FromMilliseconds(100), Timeout.InfiniteTimeSpan);
            return;
        }

        if (!playing) await ResumeAsync();
        else if (state is { Active: true, Suspended: false } && Manager.CanSuspend)
        {
            _watch?.Dispose();
            if (await Manager.SuspendAsync(_stop.Token)) Announced?.Invoke("Efeitos suspensos durante o jogo.", NoticeKind.Information);
            Changed?.Invoke();
        }
    }

    private void OnPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        // O Windows avisa várias vezes ao trocar de tema: espera ele terminar.
        if (e.Category == UserPreferenceCategory.General && Settings.Enabled && !_stop.IsCancellationRequested) _theme.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    private async Task FollowThemeAsync()
    {
        if (Manager.NeedsReapply(Settings)) await ResumeAsync();
        else Changed?.Invoke(); // A cor das pastas muda com o tema mesmo quando os módulos continuam iguais.
    }

    /// <summary>Acompanha o Explorador só enquanto há efeito nele.</summary>
    private void Watch()
    {
        _watch?.Dispose();
        _watch = null;
        if (_stop.IsCancellationRequested || Manager.State is not { Active: true, Suspended: false }) return;
        _watch = ExplorerWatch.Start(code =>
        {
            if (_stop.IsCancellationRequested) return;
            if (_crashes.Exited(code, DateTime.UtcNow)) _ = ReactAsync(BlockAsync);
            else _rewatch.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan); // O Windows abre outro Explorador em instantes.
        });
        if (!_watch.IsWatching) _rewatch.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
    }

    private async Task BlockAsync()
    {
        LocalLog.Error("O Explorador travou com o Windows Glass ligado. Os efeitos dele foram desligados.");
        await Manager.BlockExplorerAsync(Settings);
        Announced?.Invoke("O Explorador fechou inesperadamente. Os efeitos dele foram desligados e serão ligados de novo amanhã. Para ligar agora: Aparência > Glass & Dock.", NoticeKind.Warning);
        _rewatch.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
        PlanRetry();
        Changed?.Invoke();
    }

    /// <summary>Uma reação por vez, sem derrubar o aplicativo se falhar.</summary>
    private async Task ReactAsync(Func<Task> reaction)
    {
        try
        {
            await _reacting.WaitAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        try
        {
            await reaction().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Encerramento.
        }
        catch (Exception e)
        {
            LocalLog.Error("Windows Glass em segundo plano.", e);
        }
        finally
        {
            _reacting.Release();
        }
    }
}
