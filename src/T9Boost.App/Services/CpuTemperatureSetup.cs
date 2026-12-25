using T9Boost.App.ViewModels;
using T9Boost.Core.Performance;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App.Services;

/// <summary>Liga e desliga a temperatura do processador. Usado pelas Configurações, pelo painel e pelo T9Recovery, com as mesmas perguntas.</summary>
public sealed class CpuTemperatureSetup(AppServices services)
{
    private const string Unchanged = "Nada foi alterado.";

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
            if (services.Settings.Current.Overlay.ReadCpuTemperature || await ui.ConfirmAsync(new("Ler a temperatura do processador?", "Um processo pequeno do T9Boost, só de leitura, precisa rodar como administrador enquanto o T9Boost estiver aberto.",
                    [new("Aviso do Windows", "Toda vez que o T9Boost abrir"), new("Durante jogos", "O aviso não aparece sozinho")], "Ativar")))
                Report(ui, await StartAsync(sensor.InstallAsync));
            return;
        }

        // Com um anticheat carregado, um driver novo no meio da partida é um risco sem necessidade.
        if (services.Guard.RunningGame is { } game)
        {
            ui.Notify($"Feche {game} antes de instalar o leitor de temperatura.", NoticeKind.Warning);
            return;
        }

        if (!await ui.ConfirmAsync(new("Mostrar a temperatura do processador?", "O Windows não oferece essa leitura. O T9Boost vai baixar e instalar o PawnIO, um driver gratuito e de código aberto, assinado pela Microsoft.",
                [new("Origem", "Página oficial do projeto, com o arquivo conferido antes de instalar"), new("Aviso do Windows", "Agora e toda vez que o T9Boost abrir"), new("Como desfazer", "Nesta opção ou no T9Recovery")], "Instalar e ativar",
                Footnote: "Se você joga FACEIT, confira antes: ele já bloqueou versões antigas deste driver. Não foi testado com o VAC."))) return;

        // Registrado antes de mudar: se algo interromper, o T9Recovery já tem como desfazer.
        var change = Registered() is null ? services.Changes.Add(ChangeKind.Driver, CpuDriver.Name, CpuDriver.Name, "Sem o driver", CpuDriver.Version.ToString()) : null;
        try
        {
            Report(ui, await StartAsync(sensor.InstallAsync));
        }
        finally
        {
            if (change is not null && !CpuDriverInstaller.IsOurs) services.Changes.Forget(change.Id);
        }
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

        if (!CpuDriverInstaller.IsOurs && Registered() is { } change) services.Changes.MarkReverted(change.Id);
    }

    private SettingChange? Registered() => services.Changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Driver);

    private async Task<CpuSensorState> StartAsync(Func<Task<CpuSensorState>> start)
    {
        var state = await start();
        // A preferência só vale se deu certo; sem isso, uma falha pediria autorização a cada abertura.
        services.Overlay.Save(o => o with { ReadCpuTemperature = state == CpuSensorState.Running });
        return state;
    }

    private void Report(IUserInterface ui, CpuSensorState state)
    {
        if (state == CpuSensorState.Running) ui.Notify("Temperatura do processador ativa.", NoticeKind.Success);
        else if (state == CpuSensorState.Declined) ui.Notify($"A autorização do Windows não foi concedida. {Unchanged}", NoticeKind.Warning);
        else if (services.CpuSensor.Error is { } error) ui.Notify(error, NoticeKind.Error);
    }
}
