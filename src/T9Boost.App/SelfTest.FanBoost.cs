using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using T9Boost.App.Controls;
using T9Boost.App.ViewModels;
using T9Boost.Core.CpuBoost;
using T9Boost.Core.Fans;
using T9Boost.Core.Recovery;
using T9Boost.Windows.Fans;

namespace T9Boost.App;

/// <summary>Fan Boost pelos botões, em uma máquina virtual sem ventoinhas: o que se confere é que nada é prometido nem inventado.</summary>
internal sealed partial class SelfTest
{
    private async Task FanBoostAsync()
    {
        app.Model.Navigate("CpuBoost");
        var cpu = (CpuBoostViewModel)app.Model.Page;
        var page = cpu.FanBoost;
        cpu.SetTabCommand.Execute("Fans");
        await Task.Delay(1500);
        Expect(page is { IsActive: false, IsTurbo: false, Fans.Count: 0 } && page.Profiles.Single(p => p.IsActive).Profile == FanProfile.Bios, "O Fan Boost começou com algo ativo.");
        Expect(page.Cooler == "Não disponível" && !page.HasFans, "O Fan Boost mostrou uma ventoinha que não existe.");
        Capture("fan-sem-sensores");

        foreach (var command in new[] { page.ActivateCommand, page.TurboCommand, page.TestCommand })
        {
            var running = command.ExecuteAsync(null);
            await Task.Delay(400);
            Capture("fan-confirmacao");
            app.Model.AnswerCommand.Execute("false");
            await running.WaitAsync(TimeSpan.FromSeconds(20));
        }

        Expect(services.FanBoost.State == FanSessionState.Off && !services.Settings.Current.Fans.Accepted && services.Changes.Active().All(c => c.Kind != ChangeKind.Fans), "Cancelar a confirmação do Fan Boost deixou algo ligado.");
        await Task.Delay(1500);
        _measures["memoria_fan_boost_mb"] = PrivateMegabytes();
        _measures["cpu_fan_boost_percentual"] = await CpuAsync(TimeSpan.FromSeconds(10));
        var csv = services.CpuBoost.History.ToCsv(MetricHistory.Session, DateTime.UtcNow);
        Expect(csv.Split("\r\n").Length > 3 && csv.Contains(";;", StringComparison.Ordinal), "O relatório não tem leituras ou preencheu sensores que não existem.");
    }

    private async Task FanReadingsAsync()
    {
        app.Model.Navigate("CpuBoost");
        var cpu = (CpuBoostViewModel)app.Model.Page;
        var page = cpu.FanBoost;
        cpu.SetTabCommand.Execute("Fans");
        await Task.Delay(2500);
        var real = services.Performance.Latest!.Sample;
        Expect(real.CpuTemperature is null, "As leituras inventadas para as fotos não saíram do aplicativo.");

        // Situação inventada, só para fotografar e conferir a página com ventoinhas que a máquina virtual não tem.
        var shown = services.Performance.Process(real with { TakenUtc = DateTime.UtcNow, CpuTemperature = 82, CpuPercent = 38, CpuWatts = 96, CpuLimit = new(90, "teste"), GpuTemperature = 61, BoardTemperature = 41 });
        CoolingStatus status = new("ITE IT8688E", FanProfile.Performance, false, null,
        [
            new("/fan/1", "CPU Fan", 1870, 86, 86, FanState.Controlled, FanResponse.Rose, 1120), new("/fan/2", "System Fan #1", 1240, 74, 74, FanState.Controlled), new("/fan/3", "System Fan #2", 0, null, null, FanState.NoRotation),
        ]);
        page.Show(shown, status);
        Expect(page is { IsActive: true, HasFans: true, Fans.Count: 3, CurveFans.Count: > 0, Curve: not null } && page.Cooler.Contains("870", StringComparison.Ordinal), "A situação das ventoinhas não chegou à página.");
        page.Fans[1].IsOpen = true;
        Capture("fan-ativo");
        ShowAt(620, "fan-perfis");
        ShowAt(1240, "fan-curva");

        var editor = Find<CurveEditor>(app.Window!)!;
        var before = page.Curve!;
        editor.Focus();
        Press(editor, Key.PageUp);
        Press(editor, Key.Up);
        Press(editor, Key.Right);
        Expect(page.Curve!.Points[1] != before.Points[1] && page.Curve.Points.Count == before.Points.Count, "Editar a curva pelo teclado não mudou o ponto escolhido.");
        Press(editor, Key.Delete);
        Expect(page.Curve!.Points.Count == before.Points.Count - 1, "Remover um ponto da curva não funcionou.");
        page.Curve = new([new(30, 30), new(90, 40)]);
        Expect(page.CurveProblem.Length > 0, "Uma curva que não esfria perto do limite foi aceita.");

        page.Show(shown, status with { IsTurbo = true, TurboUntilUtc = DateTime.UtcNow.AddMinutes(14), Fans = [.. status.Fans.Select(f => f.State == FanState.Controlled ? f with { Requested = 100, Percent = 100 } : f)] });
        Expect(page.IsTurbo && page.TurboNote.Contains("100%", StringComparison.Ordinal), "O Turbo Cooling ligado não apareceu.");
        page.IsAdvanced = true;
        ShowAt(1900, "fan-diagnostico");
        ShowAt(2600, "fan-avancado");
        Scroll(app.Window!, 0);
        Capture("fan-turbo");
        page.IsAdvanced = false;

        void ShowAt(double offset, string name)
        {
            Scroll(app.Window!, offset);
            app.Window!.UpdateLayout();
            Capture(name);
        }
    }

    private static void Press(UIElement target, Key key) => target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? Find<T>(child)) is { } found) return found;
        }

        return null;
    }
}
