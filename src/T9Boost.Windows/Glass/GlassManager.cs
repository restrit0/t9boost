using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;
using T9Boost.Core.Icons;

namespace T9Boost.Windows.Glass;

public enum GlassCondition
{
    Off,
    Active,
    Suspended,

    /// <summary>Deveria estar ativo, mas o motor não confirma nenhum efeito agora.</summary>
    Interrupted,
}

/// <summary>Situação lida do motor, nunca presumida a partir das preferências.</summary>
/// <param name="DockSize">Altura e tamanho dos ícones da barra flutuante, que dependem de um módulo próprio.</param>
/// <param name="Zoom">Ícones que crescem sob o ponteiro, também com módulo próprio.</param>
/// <param name="Folders">A pasta comum com o desenho do T9Boost.</param>
public sealed record GlassReading(GlassCondition Condition, GlassHostKind Host, IReadOnlyDictionary<GlassPart, GlassPartStatus> Parts, GlassPartStatus DockSize = GlassPartStatus.Off, GlassPartStatus Zoom = GlassPartStatus.Off, GlassPartStatus Folders = GlassPartStatus.Off)
{
    public IReadOnlyList<GlassPart> Unavailable => [.. Parts.Where(p => p.Value is GlassPartStatus.Failed or GlassPartStatus.Incompatible).Select(p => p.Key)];

    /// <summary>Tudo o que foi pedido está de pé. Uma parte aplicada não basta: a barra pode ter ficado para trás.</summary>
    public bool IsWhole => Condition == GlassCondition.Active && !Parts.Values.Append(DockSize).Append(Zoom).Append(Folders).Contains(GlassPartStatus.Failed);

    /// <summary>Algo foi desligado depois de uma falha.</summary>
    public bool HasBlocked => Parts.Values.Append(DockSize).Append(Zoom).Append(Folders).Contains(GlassPartStatus.Incompatible);
}

/// <summary>
/// Liga, muda, suspende e desfaz o Windows Glass. Toda mudança é registrada antes de começar, confirmada pelo motor antes de ser
/// anunciada e desfeita se falhar.
/// </summary>
/// <param name="executable">Programa que religa o efeito ao entrar no Windows; nulo para não registrar nada.</param>
public sealed class GlassManager(string directory, HttpClient http, ElevatedRunner elevated, string? executable)
{
    private const string FolderIcons = "folder-icons";
    private const string NotApplied = "Não foi possível aplicar o efeito. Suas configurações foram preservadas.";
    private static readonly TimeSpan ConfirmLimit = TimeSpan.FromSeconds(60), PreparationLimit = TimeSpan.FromMinutes(4), Stability = TimeSpan.FromSeconds(6), CrashWindow = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly GlassStateStore _state = new(directory);
    private readonly GlassFiles _files = new(http);
    private readonly OwnWindhawk _own = new(directory, new GlassFiles(http));

    /// <summary>Uma falha só vale para a versão do T9Boost em que aconteceu.</summary>
    private static readonly string App = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(GlassManager).Assembly)!.InformationalVersion;

    public GlassState State => _state.Load();

    /// <summary>Quando religar sozinho o que falhou; nulo se nada falhou ou se só o usuário pode pedir.</summary>
    public DateTime? RetryAtUtc => State is { Active: true, Host: not GlassHostKind.Installed } state ? state.RetryAt(App) : null;
    public bool HasOwnComponents => _own.IsInstalled;

    /// <summary>Falso no Windhawk instalado do usuário: cada mudança nele pede administrador, o que tiraria o jogo da tela.</summary>
    public bool CanSuspend => State.Host != GlassHostKind.Installed;

    /// <summary>Qual motor seria usado agora. Dois ao mesmo tempo disputariam os mesmos processos, por isso o do usuário tem preferência.</summary>
    public (GlassHostKind Kind, WindhawkInstall? Install) FindHost()
    {
        var (kind, install) = WindhawkLocator.FindInstalled() is { } installed ? (GlassHostKind.Installed, installed)
            : WindhawkLocator.FindPortable(directory) is { } portable ? (GlassHostKind.Portable, portable) : (GlassHostKind.Own, null);
        return install is null || GlassCatalog.Supports(install.Version) ? (kind, install)
            : throw new GlassException($"Você já usa o Windhawk {install.Version}, que o T9Boost ainda não sabe controlar. Nada foi alterado.");
    }

    public GlassReading Read(GlassSettings settings)
    {
        var state = State;
        var (kind, install) = Current(state);
        var store = install?.Store ?? _own.Store;
        var created = CreatedIn(kind, state, store);
        var reports = state is { Active: true, Suspended: false } ? Reports(store.EngineData) : [];
        var running = reports.Count == 0 ? [] : WindowsInterface.RunningProcesses();
        var parts = Enum.GetValues<GlassPart>().ToDictionary(p => p, p => StatusOf(GlassCatalog.For(p), settings.Parts.Contains(p)));
        var size = StatusOf(GlassCatalog.TaskbarSize, settings.Dock.Normalize().Enabled && settings.Parts.Contains(GlassPart.Taskbar) && parts[GlassPart.Taskbar] != GlassPartStatus.UserOwned);

        var zoom = StatusOf(GlassCatalog.TaskbarZoom, settings.Dock.Zoom > 0 && settings.Parts.Contains(GlassPart.Taskbar) && parts[GlassPart.Taskbar] != GlassPartStatus.UserOwned);

        var condition = !state.Active ? GlassCondition.Off : state.Suspended ? GlassCondition.Suspended : parts.ContainsValue(GlassPartStatus.Applied) ? GlassCondition.Active
            : reports.Count > 0 && parts.ContainsValue(GlassPartStatus.WhenOpened) ? GlassCondition.Active : GlassCondition.Interrupted;
        return new(condition, kind, parts, size, zoom, StatusOf(GlassCatalog.FolderIcons, settings.FolderIcons && kind != GlassHostKind.Installed && File.Exists(FolderLibrary)));

        GlassPartStatus StatusOf(GlassModule module, bool wanted) => install is not null && !created.Contains(module.Id) && store.Exists(module.Id) ? GlassPartStatus.UserOwned
            : !state.Active || !wanted ? GlassPartStatus.Off
            : state.Blocked.Contains(module.Id) || (GlassCatalog.IsOptional(module) && state.Blocked.Contains(GlassCatalog.Taskbar.Id)) ? GlassPartStatus.Incompatible
            : state.Suspended ? GlassPartStatus.Off
            : reports.Count == 0 ? GlassPartStatus.Failed : GlassStatus.Of(module, reports, running);
    }

    /// <summary>Liga o efeito ou aplica uma mudança. Só retorna depois de o motor confirmar.</summary>
    public async Task<GlassReading> ApplyAsync(GlassSettings settings, IProgress<string>? progress, CancellationToken cancellation)
    {
        using var turn = await EnterAsync(cancellation).ConfigureAwait(false);
        return await ApplyInsideAsync(settings, progress, cancellation).ConfigureAwait(false);
    }

    /// <summary>Baixa e prepara o motor próprio, sem ligar nada.</summary>
    public async Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellation)
    {
        using var turn = await EnterAsync(cancellation).ConfigureAwait(false);
        if (!_own.IsComplete) await _own.InstallAsync(progress, cancellation).ConfigureAwait(false);
    }

    /// <summary>Devolve a aparência original. Os arquivos ficam prontos para religar.</summary>
    public async Task DisableAsync(CancellationToken cancellation = default)
    {
        using var turn = await EnterAsync(cancellation).ConfigureAwait(false);
        await UndoAsync(State).ConfigureAwait(false);
    }

    /// <summary>Desfaz tudo e remove o que o T9Boost instalou. O Windhawk do usuário e os módulos dele ficam como estão.</summary>
    /// <returns>Falso quando restaram arquivos em uso, apagados na próxima abertura.</returns>
    public async Task<bool> RemoveAsync(CancellationToken cancellation = default)
    {
        bool clean;
        using (await EnterAsync(cancellation).ConfigureAwait(false))
        {
            await UndoAsync(State).ConfigureAwait(false);
            clean = _own.Remove();
            File.Delete(_state.FilePath);
        }

        if (clean && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        return clean;
    }

    /// <summary>Desliga os efeitos enquanto um jogo está aberto. No motor próprio, nada do Windhawk continua em execução.</summary>
    public async Task<bool> SuspendAsync(CancellationToken cancellation = default)
    {
        using var turn = await EnterAsync(cancellation).ConfigureAwait(false);
        var state = State;
        if (state is not { Active: true, Suspended: false } || state.Host == GlassHostKind.Installed) return false;
        _state.Update(s => s with { Suspended = true });
        if (state.Host == GlassHostKind.Own) return await _own.StopAsync().ConfigureAwait(false);
        if (WindhawkLocator.Read(state.PortableRoot) is not { } install) return false;
        foreach (var id in state.Created.Where(install.Store.IsOurs)) install.Store.SetDisabled(id, true);
        return await UnloadedAsync(install.EngineData, state.Created).ConfigureAwait(false);
    }

    /// <summary>Uma nova tentativa pedida pelo usuário para uma parte que falhou.</summary>
    public void Retry(GlassPart part) => _state.Update(s => s with { Blocked = [.. s.Blocked.Where(b => GlassCatalog.Find(b)?.Parts.Contains(part) != true)], Failures = 0 });

    /// <summary>O mesmo para tudo o que falhou, inclusive o que não pertence a uma parte, como a pasta comum.</summary>
    public void RetryAll() => _state.Update(s => s with { Blocked = [], Failures = 0 });

    /// <summary>
    /// Ao entrar no Windows e ao abrir o T9Boost: resolve mudanças interrompidas, confere se uma atualização do Windows quebrou algo e
    /// religa o efeito. Não pede administrador.
    /// </summary>
    public async Task<GlassReading> ResumeAsync(GlassSettings settings, CancellationToken cancellation)
    {
        using var turn = await EnterAsync(cancellation).ConfigureAwait(false);
        _own.CleanLeftovers();
        var state = State;
        foreach (var retired in GlassCatalog.Retired.Where(m => GlassCatalog.Modules.Any(now => now.Id == m.Id) || !state.Created.Contains(m.Id))) GlassFiles.DeleteModule(_own.Store.EngineData, retired);
        if (state.Host == GlassHostKind.Installed)
        {
            // Mudar este exigiria administrador: o próprio serviço dele já manteve o efeito.
            if (state.Changing) _state.Update(s => s with { Changing = false });
            return Read(settings);
        }

        if (!settings.Enabled || (state.Changing && !state.Active))
        {
            if (state.Active || state.Changing || _own.IsRunning) await UndoAsync(state).ConfigureAwait(false);
            return Read(settings);
        }

        if (!state.Active) return Read(settings);
        if (state.Host == GlassHostKind.Own && FindHost().Kind != GlassHostKind.Own)
        {
            await UndoAsync(state).ConfigureAwait(false);
            throw new GlassException("O Windows Glass foi desligado porque agora há outro Windhawk no computador. Ligue de novo para usar os dois juntos.");
        }

        // Só falhas próximas indicam um problema do efeito: duas em semanas diferentes, não.
        var recent = DateTime.UtcNow - CrashWindow;
        if (state.CheckedUtc != default && WindowsInterface.ExplorerCrashes(state.CheckedUtc > recent ? state.CheckedUtc : recent) >= 2) BlockExplorerInside();
        var retry = RetryAtUtc <= DateTime.UtcNow;
        if (retry)
        {
            LocalLog.Info($"Windows Glass: nova tentativa de {string.Join(", ", State.Blocked)}.");
            _state.Update(s => s with { Blocked = [] });
        }

        var healthy = !retry && state is { Changing: false, Suspended: false } && state.Build == WindowsInterface.BuildWithRevision && state.Plan == GlassPlan.Revision && state.Applied.SequenceEqual(TokensFor(settings, state.Host)) && Read(settings).IsWhole;
        return healthy ? Read(settings) : await ApplyInsideAsync(settings, null, cancellation).ConfigureAwait(false);
    }

    /// <summary>O Explorador travou com o efeito ligado: desliga o que atua nele e mantém o restante.</summary>
    public async Task<GlassReading> BlockExplorerAsync(GlassSettings settings)
    {
        using var turn = await EnterAsync(default).ConfigureAwait(false);
        BlockExplorerInside();
        return Read(settings);
    }

    /// <summary>O tema do Windows mudou para um que pede outro material?</summary>
    public bool NeedsReapply(GlassSettings settings) => State is { Active: true, Suspended: false, Host: not GlassHostKind.Installed } state && !state.Applied.SequenceEqual(TokensFor(settings, state.Host));

    private async Task<GlassReading> ApplyInsideAsync(GlassSettings settings, IProgress<string>? progress, CancellationToken cancellation)
    {
        if (WindowsInterface.Build < GlassCatalog.MinimumBuild) throw new GlassException("Este efeito não é compatível com sua versão do Windows.");
        if (settings.Parts.Count == 0) throw new GlassException("Escolha pelo menos um componente.");
        var previous = State;
        var (kind, install) = FindHost();
        if (previous.Active && previous.Host != kind)
        {
            await UndoAsync(previous).ConfigureAwait(false);
            previous = State;
        }

        var current = _state.Update(s => s.ForBuild(WindowsInterface.BuildWithRevision) with { Host = kind, PortableRoot = kind == GlassHostKind.Portable ? install!.Root : null, Changing = true });
        var tokens = TokensFor(settings, kind);
        try
        {
            if (kind == GlassHostKind.Own && !_own.IsComplete)
            {
                await _own.StopAsync().ConfigureAwait(false);
                await _own.InstallAsync(progress, cancellation).ConfigureAwait(false);
            }

            progress?.Report("Aplicando os efeitos...");
            var store = install?.Store ?? _own.Store;
            var created = CreatedIn(kind, current, store);
            // Quem já ajusta a altura da barra por conta própria continua com o ajuste dele.
            var resized = !current.Blocked.Contains(GlassCatalog.TaskbarSize.Id) && !IsUsers(GlassCatalog.TaskbarSize);
            var available = Plans(tokens, resized)!.Where(p => !IsUsers(p.Module)).ToList();
            if (available.Count == 0) throw new GlassException("Você já personaliza esses componentes no Windhawk. Nada foi alterado.");
            var wanted = Usable(available, current.Blocked);
            if (wanted.Count == 0) throw new GlassException("O efeito está temporariamente indisponível nesta versão do Windows.");
            if (WindowsInterface.Transparency == 0)
            {
                _state.Update(s => s with { OriginalTransparency = 0 });
                WindowsInterface.Transparency = 1;
            }

            using var explorer = ExplorerWatch.Start();
            wanted = await WriteAsync(kind, install, settings, wanted, progress, cancellation).ConfigureAwait(false);
            progress?.Report(wanted.Any(p => GlassCatalog.IsOptional(p.Module)) ? "Confirmando com o Windows. A primeira vez pode levar alguns minutos..." : "Confirmando com o Windows...");
            var failed = await ConfirmAsync(store.EngineData, wanted, explorer, cancellation).ConfigureAwait(false);
            if (failed.Count > 0)
            {
                LocalLog.Error($"Windows Glass: sem confirmação de {string.Join(", ", failed.Select(f => f.Id))} no Windows {current.Build}; Explorador travou: {explorer.Crashed}.");
                // Sem internet, a altura e o zoom da barra não têm como ser preparados: não é incompatibilidade, e a próxima entrada tenta de novo.
                var offline = !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
                _state.Update(s => s.Block(failed.Where(f => !(offline && GlassCatalog.IsOptional(f))).Select(f => f.Id), App, DateTime.UtcNow, explorer.Crashed));
                resized &= !failed.Contains(GlassCatalog.TaskbarSize);
                var remaining = Usable(Plans(tokens, resized)!.Where(p => !IsUsers(p.Module)), [.. current.Blocked, .. failed.Select(f => f.Id)]);
                if (remaining.Count == 0) throw new GlassException(NotApplied);
                await WriteAsync(kind, install, settings, remaining, progress, cancellation).ConfigureAwait(false);
            }

            _state.Update(s => s with { Active = true, Suspended = false, Changing = false, Applied = [.. tokens], Plan = GlassPlan.Revision, CheckedUtc = DateTime.UtcNow });
            if (kind == GlassHostKind.Own)
            {
                WindowsInterface.SetStartWithSession(executable);
                _own.DiscardSymbols();
            }

            return Read(settings);

            bool IsUsers(GlassModule module) => install is not null && !created.Contains(module.Id) && store.Exists(module.Id);
        }
        catch (Exception e)
        {
            await RollBackAsync(previous, tokens).ConfigureAwait(false);
            if (e is GlassException or ElevationDeclinedException or OperationCanceledException) throw;
            LocalLog.Error("Windows Glass.", e);
            throw new GlassException(NotApplied, e);
        }
    }

    /// <summary>Altura e zoom só fazem sentido junto com o módulo que desenha a barra.</summary>
    private static List<GlassModulePlan> Usable(IEnumerable<GlassModulePlan> plans, IReadOnlyList<string> blocked)
    {
        var usable = plans.Where(p => !blocked.Contains(p.Module.Id)).ToList();
        if (usable.All(p => p.Module != GlassCatalog.Taskbar)) usable.RemoveAll(p => GlassCatalog.IsOptional(p.Module));
        return usable;
    }

    /// <summary>Volta ao que estava em vigor antes: o ajuste anterior ou a aparência original.</summary>
    private async Task RollBackAsync(GlassState previous, IReadOnlyList<string> failedTokens)
    {
        try
        {
            if (previous.Active && previous.Applied.SequenceEqual(failedTokens) && State.Blocked.SequenceEqual(previous.Blocked))
            {
                // Interrompido ou sem resposta ao religar o mesmo ajuste: não é incompatibilidade. Fica para a próxima abertura.
                _state.Update(s => s with { Changing = false, Suspended = previous.Suspended });
                return;
            }

            if (previous.Active && previous.Host != GlassHostKind.Installed && !previous.Applied.SequenceEqual(failedTokens) && Plans(previous.Applied, !State.Blocked.Contains(GlassCatalog.TaskbarSize.Id)) is { } plans)
            {
                var usable = Usable(plans, State.Blocked);
                if (usable.Count > 0)
                {
                    Write(previous.Host == GlassHostKind.Portable ? WindhawkLocator.Read(previous.PortableRoot)!.Store : _own.Store, usable);
                    if (previous.Host == GlassHostKind.Own && !previous.Suspended) _own.Start();
                    _state.Update(s => s with { Active = true, Changing = false, Suspended = previous.Suspended, Applied = previous.Applied });
                    return;
                }
            }

            if (previous.Active && previous.Host == GlassHostKind.Installed)
            {
                // Nada mudou se o administrador recusou; o que já estava aplicado continua.
                _state.Update(s => s with { Changing = false, Active = true, Applied = previous.Applied });
                return;
            }

            await UndoAsync(State).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Continua marcado como interrompido: a próxima abertura tenta de novo.
            LocalLog.Error("Windows Glass: a volta à aparência anterior não terminou.", e);
        }
    }

    /// <returns>O que foi gravado, que pode não incluir os módulos dispensáveis.</returns>
    private async Task<List<GlassModulePlan>> WriteAsync(GlassHostKind kind, WindhawkInstall? install, GlassSettings settings, List<GlassModulePlan> plans, IProgress<string>? progress, CancellationToken cancellation)
    {
        switch (kind)
        {
            case GlassHostKind.Installed:
                var parts = settings.Parts.Where(p => plans.Any(x => x.Module.Parts.Contains(p)));
                await RunElevatedAsync(ElevatedOperation.GlassApply, GlassPlan.ToTokens(settings.Level, parts, dark: false, settings.Dock, plans.Any(p => p.Module == GlassCatalog.TaskbarSize)), progress, cancellation).ConfigureAwait(false);
                break;
            case GlassHostKind.Portable:
                plans = Without(await _files.PrepareModulesAsync(install!.EngineData, install.CompilerPath, plans.Select(p => p.Module), cancellation).ConfigureAwait(false));
                Write(install.Store, plans);
                break;
            default:
                plans = Without(await _files.PrepareModulesAsync(_own.Store.EngineData, _own.CompilerPath, plans.Select(p => p.Module), cancellation).ConfigureAwait(false));
                Write(_own.Store, plans);
                _own.Start();
                break;
        }

        return plans;

        // Sem o módulo de altura os estilos da barra também mudam: ela é desenhada para a altura do Windows.
        List<GlassModulePlan> Without(IReadOnlyList<GlassModule> missing) => missing.Count == 0 ? plans
            : [.. (missing.Contains(GlassCatalog.TaskbarSize) ? Plans(TokensFor(settings, kind), resized: false)! : plans).Where(p => !missing.Contains(p.Module) && plans.Any(x => x.Module == p.Module))];
    }

    /// <summary>Grava os módulos pedidos e retira os que o T9Boost criou e não são mais desejados.</summary>
    private void Write(IGlassModuleStore store, IReadOnlyList<GlassModulePlan> plans)
    {
        var before = State.Created;
        var wanted = plans.Select(p => p.Module.Id).ToList();
        _state.Update(s => s with { Created = [.. before.Union(wanted)] }); // Antes de criar: uma interrupção nunca deixa um módulo sem dono.
        foreach (var plan in plans) store.Write(plan);
        foreach (var id in before.Except(wanted).Where(store.IsOurs)) store.Delete(id);
        _state.Update(s => s with { Created = wanted });
    }

    private async Task UndoAsync(GlassState state)
    {
        _state.Update(s => s with { Changing = true });
        switch (state.Host)
        {
            case GlassHostKind.Installed when InstalledGlass.Created.Count > 0:
                if (ElevatedRunner.IsAdministrator) InstalledGlass.Remove();
                else await RunElevatedAsync(ElevatedOperation.GlassRemove, [], null, default).ConfigureAwait(false);
                break;
            case GlassHostKind.Portable when WindhawkLocator.Read(state.PortableRoot) is { } install:
                foreach (var id in state.Created.Where(install.Store.IsOurs)) install.Store.Delete(id);
                if (WindhawkLocator.RunningPaths().Contains(install.Executable, StringComparer.OrdinalIgnoreCase) && !await UnloadedAsync(install.EngineData, state.Created).ConfigureAwait(false)) LocalLog.Error("Windows Glass: o Windhawk do usuário ainda não retirou os módulos.");
                foreach (var id in state.Created) GlassFiles.DeleteModule(install.EngineData, GlassCatalog.Find(id)!);
                break;
        }

        WindowsInterface.SetStartWithSession(null);
        if (!await _own.StopAsync().ConfigureAwait(false)) throw new GlassException("O Windhawk não encerrou. Reinicie o computador e tente de novo.");
        // Só devolve se ainda estiver como o T9Boost deixou.
        if (state.OriginalTransparency == 0 && WindowsInterface.Transparency == 1) WindowsInterface.Transparency = 0;
        _state.Update(s => s with { Active = false, Suspended = false, Changing = false, Created = [], Applied = [], OriginalTransparency = null });
    }

    private void BlockExplorerInside()
    {
        var modules = GlassCatalog.Modules.Where(m => m.Processes.Contains("explorer.exe")).Select(m => m.Id).ToList();
        var state = _state.Update(s => s.Block(modules, App, DateTime.UtcNow, crashed: true) with { CheckedUtc = DateTime.UtcNow });
        if (state.Host == GlassHostKind.Installed) return; // O aviso orienta o usuário: retirar agora exigiria administrador.
        var store = state.Host == GlassHostKind.Portable ? WindhawkLocator.Read(state.PortableRoot)?.Store : _own.Store;
        if (store is not null)
            foreach (var id in state.Created.Intersect(modules).Where(store.IsOurs)) store.Delete(id);
        _state.Update(s => s with { Created = [.. s.Created.Except(modules)] });
    }

    private async Task<IReadOnlyList<GlassModule>> ConfirmAsync(string engineData, IReadOnlyList<GlassModulePlan> plans, ExplorerWatch explorer, CancellationToken cancellation)
    {
        var modules = plans.Select(p => p.Module).ToList();
        var inExplorer = modules.Where(m => m.Processes.Contains("explorer.exe")).ToList();
        var limit = Stopwatch.StartNew();
        var preparing = false;
        List<GlassModule> missing;
        do
        {
            await Task.Delay(400, cancellation).ConfigureAwait(false);
            var reports = Reports(engineData);
            var running = WindowsInterface.RunningProcesses();
            missing = [.. modules.Where(m => reports.Count == 0 || GlassStatus.Of(m, reports, running) == GlassPartStatus.Failed)];
            preparing = missing.Count > 0 && missing.All(m => reports.Any(r => r.ModuleId == m.Id && r.IsPreparing));
        }
        while (missing.Count > 0 && !explorer.Crashed && limit.Elapsed < (preparing ? PreparationLimit : ConfirmLimit));

        // Nenhuma notícia do motor é um problema dele, e não uma incompatibilidade dos módulos.
        if (!explorer.Crashed && Reports(engineData).Count == 0) throw new GlassException(NotApplied);

        // Um estilo incompatível costuma derrubar o Explorador nos primeiros segundos, e não na hora em que é carregado.
        var steady = Stopwatch.StartNew();
        while (inExplorer.Count > 0 && !explorer.Crashed && steady.Elapsed < Stability) await Task.Delay(400, cancellation).ConfigureAwait(false);
        return explorer.Crashed ? [.. missing.Union(inExplorer)] : missing;
    }

    private async Task<bool> UnloadedAsync(string engineData, IReadOnlyList<string> modules)
    {
        for (var i = 0; i < 40; i++)
        {
            if (!Reports(engineData).Any(r => r.IsLoaded && modules.Contains(r.ModuleId))) return true;
            await Task.Delay(400).ConfigureAwait(false);
        }

        return false;
    }

    private async Task RunElevatedAsync(ElevatedOperation operation, IReadOnlyList<string> tokens, IProgress<string>? progress, CancellationToken cancellation)
    {
        var messages = await elevated.RunAsync(operation, tokens, simulate: false, progress, cancellation).ConfigureAwait(false);
        if (messages.Select(m => m.Error).FirstOrDefault(e => e is not null) is { } error) throw new GlassException(error);
    }

    // O Windhawk instalado não acompanha a troca de tema sem administrador: usa o material que serve para os dois.
    private static IReadOnlyList<string> TokensFor(GlassSettings settings, GlassHostKind kind) =>
        [.. GlassPlan.ToTokens(settings.Level, settings.Parts, kind != GlassHostKind.Installed && WindowsInterface.IsDark, settings.Dock), .. settings.FolderIcons && kind != GlassHostKind.Installed ? [FolderIcons] : Array.Empty<string>()];

    /// <summary>O pedido guardado, com a pasta comum. Ela nunca chega ao processo administrativo, que só aceita valores fechados.</summary>
    private IReadOnlyList<GlassModulePlan>? Plans(IReadOnlyList<string> tokens, bool resized)
    {
        var folders = tokens.Count > 0 && tokens[^1] == FolderIcons;
        var plans = GlassPlan.FromTokens(folders ? [.. tokens.SkipLast(1)] : tokens, resized);
        return folders && plans is not null && File.Exists(FolderLibrary) ? [.. plans, GlassPlan.FolderIcons(FolderLibrary, File.Exists(ExplorerLibrary) ? ExplorerLibrary : null)] : plans;
    }

    /// <summary>Montada pela página Ícones. Sem ela, a pasta comum continua a do Windows.</summary>
    public string FolderLibrary => Path.Combine(directory, IconCatalog.FolderLibrary);

    /// <summary>O desenho do Explorador na barra de tarefas.</summary>
    public string ExplorerLibrary => Path.Combine(directory, IconCatalog.ExplorerLibrary);

    private static IReadOnlyList<string> CreatedIn(GlassHostKind kind, GlassState state, IGlassModuleStore store) =>
        [.. (kind == GlassHostKind.Installed ? InstalledGlass.Created : state.Host == kind ? state.Created : []).Where(id => !store.Exists(id) || store.IsOurs(id))];

    private (GlassHostKind Kind, WindhawkInstall? Install) Current(GlassState state)
    {
        if (state is { Active: true, Host: GlassHostKind.Own }) return (GlassHostKind.Own, null);
        if (state is { Active: true, Host: GlassHostKind.Portable } && WindhawkLocator.Read(state.PortableRoot) is { } portable) return (GlassHostKind.Portable, portable);
        try
        {
            return FindHost();
        }
        catch (GlassException)
        {
            return (GlassHostKind.Own, null);
        }
    }

    /// <summary>Situação que o motor mantém em arquivos abertos por ele. Ignora sobras de um motor que já saiu.</summary>
    private static IReadOnlyList<GlassModuleReport> Reports(string engineData)
    {
        var folder = Path.Combine(engineData, "ModsWritable", "mod-status");
        if (!Directory.Exists(folder)) return [];
        var engines = WindhawkLocator.RunningIds();
        var reports = new List<GlassModuleReport>();
        foreach (var file in Directory.GetFiles(folder))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.Unicode);
                if (GlassModuleReport.Parse(Path.GetFileName(file), reader.ReadToEnd()) is { } report && engines.Contains(report.Engine)) reports.Add(report);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // O arquivo some no instante em que o módulo é retirado.
            }
        }

        return reports;
    }

    private async Task<IDisposable> EnterAsync(CancellationToken cancellation)
    {
        await _one.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            // A entrada no Windows e o T9Boost aberto são processos diferentes e usam os mesmos arquivos.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var file = new FileStream(Path.Combine(directory, "trava"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                    return new Ending(() =>
                    {
                        file.Dispose();
                        _one.Release();
                    });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 480)
                {
                    await Task.Delay(250, cancellation).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            _one.Release();
            throw;
        }
    }
}

/// <summary>Percebe, por evento do Windows e sem consultas repetidas, se o Explorador travou.</summary>
public sealed class ExplorerWatch : IDisposable
{
    private readonly Process? _process;

    private ExplorerWatch(Process? process, Action<int>? exited)
    {
        _process = process;
        if (process is null) return;
        process.Exited += (_, _) => Finished(exited);
        process.EnableRaisingEvents = true;
    }

    /// <summary>Verdadeiro quando o processo terminou com um código de falha do Windows.</summary>
    public bool Crashed { get; private set; }

    public static ExplorerWatch Start(Action<int>? exited = null)
    {
        try
        {
            return new(WindowsInterface.ExplorerProcess is { } id ? Process.GetProcessById(id) : null, exited);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return new(null, null); // O Explorador fechou neste instante.
        }
    }

    public bool IsWatching => _process is not null;

    private void Finished(Action<int>? exited)
    {
        try
        {
            var code = _process!.ExitCode;
            Crashed = (uint)code >= 0xC0000000;
            exited?.Invoke(code);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            LocalLog.Error("Término do Explorador.", e);
        }
    }

    public void Dispose() => _process?.Dispose();
}
