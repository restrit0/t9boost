using System.IO;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;
using T9Boost.Core.Performance;
using T9Boost.Core.Persistence;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>Liga e desliga a temperatura do processador. Usado pelas Configurações, pelo painel e pelo T9Recovery, com as mesmas perguntas.</summary>
public sealed class CpuTemperatureSetup(AppServices services)
{
    private const string Unchanged = "Nada foi alterado.";
    private int _ensuring;

    /// <summary>
    /// Começa a leitura sem clique do usuário, ao abrir o painel ou uma página. Com a autorização guardada, começa na hora e sem aviso, também
    /// logo depois de ligar o PC. Sem ela, pede uma única vez e a guarda; se não der certo, espera o clique.
    /// </summary>
    public async void Ensure()
    {
        if (!Options.ReadCpuTemperature || services.CpuSensor.State != CpuSensorState.Off || Interlocked.Exchange(ref _ensuring, 1) == 1) return;
        try
        {
            var permission = await Task.Run(() => services.CpuSensor.Permission);
            if (permission == CpuPermission.Missing) await services.Guard.Ready; // O T9Boost pode ter sido aberto no meio de uma partida.
            switch (CpuStartPolicy.Decide(Options, CpuSensors.IsDriverInstalled, permission, services.Guard.Activity is not null))
            {
                case CpuStart.Silent: services.CpuSensor.StartSilently(); break;
                case CpuStart.AskThisTime: services.CpuSensor.Start(); break;
                case CpuStart.AskAndKeep: await KeepAsync(); break;
            }
        }
        catch (Exception e)
        {
            LocalLog.Error("Início da leitura do processador.", e);
        }
        finally
        {
            Volatile.Write(ref _ensuring, 0);
        }
    }

    /// <summary>O clique em "ver °C" de quem já tinha ativado a leitura.</summary>
    public Task RetryAsync()
    {
        if (services.CpuSensor.State is CpuSensorState.Running or CpuSensorState.Starting) return Task.CompletedTask;
        if (Options.CpuPrompt == CpuPrompt.Once && !services.CpuSensor.StartsWithoutPrompt) return KeepAsync();
        services.CpuSensor.Start();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Roda no instalador, já autorizado por ele: quem lê a temperatura não precisa autorizar de novo depois de instalar ou atualizar. Não faz
    /// nada para quem não ativou a leitura, escolheu o aviso ou usa outra conta.
    /// </summary>
    /// <returns>Verdadeiro se a autorização está guardada.</returns>
    internal static bool AllowFromInstaller(AppPaths paths, string directory)
    {
        if (!File.Exists(paths.DatabaseFile)) return false;
        var database = new Database(paths.DatabaseFile);
        var settings = new SettingsStore(database);
        if (settings.Current.Overlay is not { ReadCpuTemperature: true, CpuPrompt: CpuPrompt.Once } || !CpuSensors.IsDriverInstalled) return false;
        if (!SensorTask.IsReady(directory))
        {
            var changes = new ChangeStore(database);
            var change = Register(changes);
            try
            {
                using var user = System.Security.Principal.WindowsIdentity.GetCurrent();
                SensorTask.Create(user.User!, directory);
            }
            catch (Exception e) when (SensorTask.IsExpected(e))
            {
                LocalLog.Warn($"Autorização do leitor na instalação: {e.Message}");
                if (change is not null) changes.Forget(change.Id);
                return false;
            }
        }

        settings.Update(s => s with { Overlay = s.Overlay with { CpuPromptProblem = null } });
        return true;
    }

    private OverlaySettings Options => services.Settings.Current.Overlay;

    public async Task ActivateAsync(IUserInterface ui)
    {
        var sensor = services.CpuSensor;
        if (sensor.State is CpuSensorState.Running or CpuSensorState.Starting) return;
        var status = CpuDriverInstaller.Status;
        if (status == CpuDriverStatus.Outdated)
        {
            ui.Notify("Há uma versão antiga do PawnIO, instalada por outro programa. Atualize por ele ou remova o PawnIO em Aplicativos instalados.", NoticeKind.Warning);
            return;
        }

        if (status == CpuDriverStatus.Ready)
        {
            if (sensor.StartsWithoutPrompt || Options is { ReadCpuTemperature: true, CpuPrompt: CpuPrompt.EveryTime })
            {
                Report(ui, await StartAsync(sensor.StartAsync));
                return;
            }

            if (Options.ReadCpuTemperature)
            {
                Report(ui, await KeepAsync());
                return;
            }

            var silent = SilentOption();
            if (await ui.ConfirmAsync(new("Ler a temperatura do processador?", "Um processo pequeno do T9Boost, só de leitura, precisa rodar como administrador enquanto o T9Boost estiver aberto.",
                    [new("Como desfazer", "Nesta opção ou no T9Recovery")], "Ativar", Option: silent)))
                await ActivateAsync(ui, silent.IsOn);
            return;
        }

        // Com um anticheat carregado, um driver novo no meio da partida é um risco sem necessidade.
        if (services.Guard.RunningGame is { } game)
        {
            ui.Notify($"Feche {game} antes de instalar o leitor de temperatura.", NoticeKind.Warning);
            return;
        }

        var option = SilentOption();
        if (!await ui.ConfirmAsync(new("Mostrar a temperatura do processador?", "O Windows não oferece essa leitura. O T9Boost vai baixar e instalar o PawnIO, um driver gratuito e de código aberto, assinado pela Microsoft.",
                [new("Origem", "Página oficial do projeto, com o arquivo conferido antes de instalar"), new("Como desfazer", "Nesta opção ou no T9Recovery")], "Instalar e ativar",
                Footnote: "Se você joga FACEIT, confira antes: ele já bloqueou versões antigas deste driver. Não foi testado com o VAC.", Option: option))) return;

        // Registrado antes de mudar: se algo interromper, o T9Recovery já tem como desfazer.
        var change = Registered(ChangeKind.Driver) is null ? services.Changes.Add(ChangeKind.Driver, CpuDriver.Name, CpuDriver.Name, "Sem o driver", CpuDriver.Version.ToString()) : null;
        try
        {
            await ActivateAsync(ui, option.IsOn);
        }
        finally
        {
            if (change is not null && !CpuDriverInstaller.IsOurs) services.Changes.Forget(change.Id);
        }
    }

    private static DialogOption SilentOption() => new("Não pedir autorização de novo", true,
        "O Windows avisa só agora. Depois, o leitor abre sozinho como administrador, e só ele.", "O Windows vai pedir a sua autorização toda vez que o T9Boost abrir.", offIsDanger: false);

    private async Task ActivateAsync(IUserInterface ui, bool silent)
    {
        services.Overlay.Save(o => o with { CpuPrompt = silent ? CpuPrompt.Once : CpuPrompt.EveryTime });
        Report(ui, silent ? await KeepAsync() : await StartAsync(() => services.CpuSensor.InstallAsync(automatic: false)));
    }

    /// <summary>Pede a autorização uma vez, começa a ler e deixa a autorização guardada no Windows.</summary>
    private async Task<CpuSensorState> KeepAsync()
    {
        var change = Register(services.Changes); // Antes de mudar: se algo interromper, o T9Recovery já tem como desfazer.
        var sensor = services.CpuSensor;
        var state = CpuSensorState.Off;
        try
        {
            state = await sensor.InstallAsync(automatic: true);
        }
        finally
        {
            if (change is not null && !SensorTask.Exists) services.Changes.Forget(change.Id);
        }

        var problem = state switch
        {
            CpuSensorState.Running => sensor.StartsWithoutPrompt ? null : sensor.Notice ?? "O Windows não aceitou guardar a autorização.",
            CpuSensorState.Declined => "A autorização do Windows não foi concedida.",
            CpuSensorState.Failed => sensor.Error,
            _ => Options.CpuPromptProblem, // Cancelado: nada se sabe de novo.
        };
        services.Overlay.Save(o => o with { ReadCpuTemperature = o.ReadCpuTemperature || state == CpuSensorState.Running, CpuPromptProblem = problem });
        return state;
    }

    private static SettingChange? Register(ChangeStore changes) => changes.Active().Any(c => c.Kind == ChangeKind.SensorTask) ? null
        : changes.Add(ChangeKind.SensorTask, "Leitor de temperatura", SensorTask.TaskName, "Com o aviso do Windows", "Sem o aviso do Windows");

    /// <summary>Quem já lê a temperatura com o aviso passa a dispensá-lo, com uma última autorização.</summary>
    public async Task DispensePromptAsync(IUserInterface ui)
    {
        if (!await ui.ConfirmAsync(new("Abrir o leitor sem avisos?", "O leitor de temperatura passa a abrir sozinho como administrador. Ele só lê a temperatura, e o resto do T9Boost continua sem essa permissão.",
                [new("Aviso do Windows", "Só mais uma vez, agora"), new("Como desfazer", "Nesta opção ou no T9Recovery")], "Abrir sem avisos"))) return;
        await services.CpuSensor.StopAsync();
        await ActivateAsync(ui, silent: true);
    }

    /// <summary>Retira a permissão permanente. A leitura em andamento continua até o T9Boost fechar.</summary>
    public async Task RestorePromptAsync(IUserInterface ui)
    {
        try
        {
            var messages = await services.Elevated.RunAsync(ElevatedOperation.CpuTaskRemove, [], simulate: false, null, default);
            if (messages.FirstOrDefault(m => m.Error is not null)?.Error is { } error) ui.Notify(error, NoticeKind.Error);
            else
            {
                services.Overlay.Save(o => o with { CpuPrompt = CpuPrompt.EveryTime, CpuPromptProblem = null });
                ui.Notify("O Windows volta a pedir autorização para ler a temperatura.", NoticeKind.Success);
            }
        }
        catch (ElevationDeclinedException)
        {
            ui.Notify($"A autorização do Windows não foi concedida. {Unchanged}", NoticeKind.Warning);
        }

        Settle();
    }

    /// <summary>O registro do T9Recovery acompanha o que existe de fato no Windows.</summary>
    private void Settle()
    {
        if (!CpuDriverInstaller.IsOurs && Registered(ChangeKind.Driver) is { } driver) services.Changes.MarkReverted(driver.Id);
        if (!SensorTask.Exists && Registered(ChangeKind.SensorTask) is { } task) services.Changes.MarkReverted(task.Id);
    }

    public void Deactivate()
    {
        services.Overlay.Save(o => o with { ReadCpuTemperature = false });
        services.CpuSensor.Stop();
    }

    public async Task RemoveAsync(IUserInterface ui)
    {
        if (services.Guard.RunningGame is { } game)
        {
            ui.Notify($"Feche {game} antes de remover o leitor de temperatura.", NoticeKind.Warning);
            return;
        }

        if (!await ui.ConfirmAsync(new("Remover o leitor de temperatura?", "O driver PawnIO sai do Windows e a temperatura do processador deixa de aparecer. O resto do painel continua igual.",
                [new("Outros programas", "Os de ventoinha ou temperatura que usam o PawnIO deixam de ler também")], "Remover"))) return;
        services.Overlay.Save(o => o with { ReadCpuTemperature = false });
        if (services.CpuSensor.IsLent) await services.FanBoost.RestoreAsync(); // Quem está usando o driver é o Fan Boost.
        await services.CpuSensor.StopAsync();
        try
        {
            var messages = await services.Elevated.RunAsync(ElevatedOperation.CpuDriverRemove, [], simulate: false, null, default);
            if (messages.FirstOrDefault(m => m.Error is not null)?.Error is { } error) ui.Notify(error, NoticeKind.Error);
            else ui.Notify("Leitor de temperatura removido.", NoticeKind.Success);
        }
        catch (ElevationDeclinedException)
        {
            ui.Notify($"A autorização do Windows não foi concedida. O driver continua instalado.", NoticeKind.Warning);
        }

        Settle();
    }

    private SettingChange? Registered(ChangeKind kind) => services.Changes.Active().FirstOrDefault(c => c.Kind == kind);

    private async Task<CpuSensorState> StartAsync(Func<Task<CpuSensorState>> start)
    {
        var state = await start();
        // A preferência só vale se deu certo; sem isso, uma falha pediria autorização a cada abertura.
        services.Overlay.Save(o => o with { ReadCpuTemperature = state == CpuSensorState.Running });
        return state;
    }

    private void Report(IUserInterface ui, CpuSensorState state)
    {
        if (state == CpuSensorState.Running && services.CpuSensor.Notice is { } notice) ui.Notify($"Temperatura do processador ativa. {notice}", NoticeKind.Warning);
        else if (state == CpuSensorState.Running) ui.Notify("Temperatura do processador ativa.", NoticeKind.Success);
        else if (state == CpuSensorState.Declined) ui.Notify($"A autorização do Windows não foi concedida. {Unchanged}", NoticeKind.Warning);
        else if (services.CpuSensor.Error is { } error) ui.Notify(error, NoticeKind.Error);
    }
}
