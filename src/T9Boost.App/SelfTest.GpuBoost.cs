using System.Diagnostics;
using System.Globalization;
using System.IO;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Cs2;
using T9Boost.Core.GpuBoost;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App;

/// <summary>
/// GPU Boost de ponta a ponta sem uma placa NVIDIA: o driver é um arquivo, obedecido por um programa de teste chamado cs2.exe, e o uso da
/// placa é calculado do FPS que o PresentMon mediu de verdade. Prova o controle, a volta ao original e a página. Não prova nada sobre o driver
/// da NVIDIA nem sobre o Counter-Strike 2, que dependem do computador do usuário.
/// </summary>
internal sealed partial class SelfTest
{
    /// <summary>Faz o papel do driver, só aqui no autoteste.</summary>
    private sealed class FileLimiter(string file) : IFrameLimiter
    {
        /// <summary>Limite que o usuário já tinha antes do T9Boost.</summary>
        public const int Original = 400;

        private int? _own = Original;

        public int? Own => _own;
        public volatile bool Fails;
        public int Writes { get; private set; }
        public string? Unavailable => null;

        public LimitState Read(string executable) => Fails ? throw new LimiterException("O driver de teste não respondeu.") : new("Counter-strike 2", _own, _own ?? 0);

        public void Write(string executable, int fps) => Store(fps);

        public void Clear(string executable, bool removeProfile) => Store(null);

        private void Store(int? fps)
        {
            if (Fails) throw new LimiterException("O driver de teste não respondeu.");
            Writes++;
            _own = fps;
            for (var tries = 0; ; tries++)
                try
                {
                    File.WriteAllText(file, (fps ?? 0).ToString(CultureInfo.InvariantCulture));
                    return;
                }
                catch (IOException) when (tries < 50)
                {
                    Thread.Sleep(20); // O programa de teste está lendo.
                }
        }
    }

    private async Task GpuBoostAsync()
    {
        if (Environment.GetEnvironmentVariable("T9BOOST_JOGO_DE_TESTE") is not { Length: > 0 } source) throw new InvalidOperationException("Falta T9BOOST_JOGO_DE_TESTE, a pasta do programa de teste.");
        var (boost, cs2) = (services.GpuBoost, services.Cs2Boost);
        await boost.RecoverAsync(); // Como na abertura do aplicativo.
        app.Model.Navigate("GpuBoost");
        var page = (GpuBoostViewModel)app.Model.Page;
        await UntilAsync(() => page.IsChecked, 30);
        Expect(page.Problem?.Contains("NVIDIA", StringComparison.Ordinal) == true && !page.CanUse && !boost.Settings.Enabled, $"Sem uma placa NVIDIA, a página precisa dizer isso e ficar desligada: {page.Problem}");
        Capture("gpu-sem-nvidia");

        var steam = Path.Combine(output, "steam-gpu");
        var (binaries, _) = CreateGame(steam, source);
        var file = Path.Combine(output, "limite.txt");
        File.WriteAllText(file, "0");
        var driver = new FileLimiter(file);
        // Uso da placa a 100 FPS. Com 97%, o primeiro passo cai no meio da faixa em que nada muda, e não em cima da borda dela.
        var load = 0.97;
        var (usage, options, locate, foreground, scale) = (boost.Usage, boost.Options, cs2.Locate, cs2.IsForeground, cs2.Scale);
        cs2.Locate = () => Cs2Locator.Find(steam, 111);
        cs2.IsForeground = _ => true;
        cs2.Refresh();
        boost.Use(driver);
        boost.Usage = s => s.Frames.Current is { } fps ? Math.Min(100, fps * Volatile.Read(ref load)) : null;
        boost.Options = new() { SaturationSeconds = 8, MarginSeconds = 10, SettleSeconds = 3, BetweenIncreases = 12, RetrySeconds = 20, DriverRetrySeconds = 1 };
        List<string> announced = [];
        void Heard(string message)
        {
            lock (announced) announced.Add(message);
        }

        boost.Announced += Heard;
        Process? game = null;
        async Task OpenAsync(string mode = "")
        {
            game = Process.Start(new ProcessStartInfo(Path.Combine(binaries, "cs2.exe"), $"limitado \"{file}\" {mode}") { UseShellExecute = false })!;
            await UntilAsync(() => boost.State.IsPlaying, 30);
            Expect(boost.State.IsPlaying || !boost.Settings.Enabled, $"A abertura do jogo não foi percebida: {boost.State}");
        }

        async Task CloseAsync()
        {
            game!.Kill(); // Aberto por este autoteste.
            await game.WaitForExitAsync();
            game.Dispose();
            game = null;
            await UntilAsync(() => services.Guard.Activity is null && !boost.State.IsPlaying, 30);
            await boost.ReactAsync();
        }

        try
        {
            await page.IdentifyAsync();
            Expect(page.CanUse, $"Com o driver de teste, a página continuou indisponível: {page.Problem}");
            await page.ValidateCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(1));
            _measures["gpu_validacao"] = string.Join(" | ", page.Checks.Select(c => $"{c.Label}: {c.Value}"));
            Expect(page.Checks.Any(c => c.Label == "OK  ·  Gravar, conferir e devolver") && driver.Own == FileLimiter.Original && boost.Manager.Active() is null, $"O ensaio não gravou, conferiu e devolveu: {_measures["gpu_validacao"]}");

            page.IsEnabled = true;
            await UntilAsync(() => boost.State.Status == "Esperando o CS2", 15);
            Expect(boost.State.Status == "Esperando o CS2" && driver.Own == FileLimiter.Original, $"Ligado sem o jogo, algo foi alterado: {boost.State}, {driver.Own}");

            // Placa cheia: o limite entra, o jogo obedece e a placa sai da saturação.
            await OpenAsync();
            var (settled, changes) = (Stopwatch.StartNew(), -1);
            await UntilAsync(() =>
            {
                if (changes != driver.Writes) (changes, settled) = (driver.Writes, Stopwatch.StartNew());
                return boost.State.Status == "Estável" && boost.Settings.Follows == true && settled.Elapsed > TimeSpan.FromSeconds(12);
            }, 90);
            var held = boost.State.Limit;
            _measures["gpu_controle"] = $"{held} FPS de limite, {page.Fps} FPS medidos, placa em {page.Gpu}, {driver.Writes} gravações";
            Expect(boost.State.Status == "Estável" && boost.Settings.Follows == true && held is >= 78 and <= 90 && driver.Own == held, $"A saturação não foi controlada: {boost.State}, {driver.Own}");
            Expect(services.Performance.Latest?.Frames.Current is { } real && real <= held * 1.05, $"O limite aparece, mas o FPS medido não obedeceu: {services.Performance.Latest?.Frames.Current:0.0} com limite de {held}");
            Expect(boost.State.Stability is not null, "A rede e os drivers não foram acompanhados durante a partida.");
            var writes = driver.Writes;
            _measures["cpu_gpu_boost_percentual"] = await CpuAsync(TimeSpan.FromSeconds(12));
            Expect(driver.Writes == writes, "Estável, o limite continuou mudando.");
            await UntilAsync(() => page.StatusTint == "Good", 5);
            Capture("gpu-estavel");
            Scroll(app.Window!, 420);
            await Task.Delay(400);
            Capture("gpu-rede");
            Scroll(app.Window!, 0);

            // Folga: o limite sobe aos poucos.
            Volatile.Write(ref load, 0.7);
            await UntilAsync(() => boost.State.Limit > held, 60);
            Expect(boost.State.Limit > held && boost.State.Limit <= Math.Ceiling(held * 1.06), $"Com folga, o limite não subiu devagar: era {held}, está em {boost.State.Limit}");

            // O driver para de responder: nada quebra, o controle para e o original volta quando ele responder.
            driver.Fails = true;
            Volatile.Write(ref load, 1.3);
            await UntilAsync(() => boost.State.Status == "Parado", 90);
            Expect(boost.State.Status == "Parado" && boost.Manager.Active() is not null, $"A falha do driver não parou o controle: {boost.State}");
            driver.Fails = false;
            Volatile.Write(ref load, 1.0);
            await CloseAsync();
            Expect(driver.Own == FileLimiter.Original && boost.Manager.Active() is null, $"Depois da falha, o limite original não voltou: {driver.Own}");
            lock (announced) Expect(announced.Count(m => m.Contains("não respondeu", StringComparison.Ordinal)) == 1, $"A falha precisa ser avisada uma vez, e só depois do jogo: {string.Join(" | ", announced)}");

            // O T9Boost fechou no meio da partida: na abertura seguinte o limite é devolvido.
            boost.Manager.Set(cs2.Installation!.Executable, 90);
            Expect(driver.Own == 90 && await boost.RecoverAsync() is not null && driver.Own == FileLimiter.Original, $"A queda não foi recuperada: {driver.Own}");

            // Calibração com o jogo aberto, antes e depois medidos pelo PresentMon.
            cs2.Scale = 0.4;
            await OpenAsync();
            await page.CalibrateCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(4));
            await UntilAsync(() => page.Comparison.Count > 0, 10);
            _measures["gpu_calibracao"] = string.Join(" | ", page.Comparison.Select(c => $"{c.Name}: {c.BeforeText} para {c.AfterText}"));
            Expect(boost.Settings.Comparison is { Verdict: GpuVerdict.Better, After.Limit: >= 78 and <= 90 } && boost.Settings.Enabled, $"A calibração não encontrou o limite conhecido: {page.Result} {_measures["gpu_calibracao"]}");
            Scroll(app.Window!, 330);
            await Task.Delay(400);
            Capture("gpu-calibracao");
            Scroll(app.Window!, 0);

            // O botão de restaurar, com o jogo aberto: tudo volta e o módulo desliga.
            await page.RestoreCommand.ExecuteAsync(null);
            Expect(driver.Own == FileLimiter.Original && !boost.Settings.Enabled && boost.Settings.Limit == 0 && boost.Manager.Active() is null, $"Restaurar não devolveu tudo: {driver.Own}, {boost.Settings}");
            await CloseAsync();

            // Um driver que só lê o limite na abertura do jogo: isso é percebido, e o limite passa a ser gravado antes.
            page.IsEnabled = true;
            await UntilAsync(() => boost.State.Status == "Esperando o CS2", 15);
            await OpenAsync("abertura");
            await UntilAsync(() => boost.Settings.Follows == false, 120);
            Expect(boost.Settings.Follows == false, $"O jogo ignorou o limite e isso não foi percebido: {boost.State}");
            await UntilAsync(() => page.Command.Length > 0, 15);
            Expect(page.Command == $"fps_max {boost.State.Advice}" && boost.State is { Limit: 0, ReopeningHelps: true }, $"O limite não valeu e a página não disse o que fazer: {boost.State}, {page.Command}");

            // Com a página à frente o jogo reduz o ritmo: ela mostra o que foi medido com o jogo à frente.
            cs2.IsForeground = _ => false;
            await UntilAsync(() => boost.State.Away is not null, 10);
            Expect(boost.State.Away is { Gpu: > 90 } && page.Gpu != "—" && page.Command.Length > 0, $"Em segundo plano, os números da partida se perderam: {boost.State}, {page.Gpu}");
            Capture("gpu-comando");
            cs2.IsForeground = _ => true;
            await CloseAsync();
            var prepared = boost.State.Prepared;
            Expect(boost.State.Status == "Pronto" && prepared is >= 60 and < 100 && driver.Own == prepared, $"O limite da próxima partida não ficou pronto: {boost.State}, {driver.Own}");
            await OpenAsync("abertura");
            await UntilAsync(() => services.Performance.Latest?.Frames.Current <= prepared * 1.05, 30);
            Expect(services.Performance.Latest?.Frames.Current <= prepared * 1.05 && boost.State.Limit == prepared, $"O jogo não abriu com o limite preparado de {prepared}: {services.Performance.Latest?.Frames.Current:0.0} FPS, {boost.State}");
            await UntilAsync(() => boost.Settings.Opens == true, 40);
            Expect(boost.Settings.Opens == true && boost.State.Status == "Estável", $"O limite valeu na abertura e isso não foi comprovado: {boost.State}");
            await CloseAsync();

            // Um jogo que ignora o driver até ao abrir: o limite não é dado como aplicado, e o do próprio jogo resolve.
            File.WriteAllText(file + ".console", "0");
            await OpenAsync("nunca");
            await UntilAsync(() => boost.Settings.Opens == false && page.Command.Length > 0, 60);
            Expect(boost.Settings.Opens == false && boost.State is { Limit: 0, Prepared: 0, ReopeningHelps: false } && driver.Own == FileLimiter.Original, $"O limite ignorado na abertura passou por aplicado: {boost.State}, {driver.Own}");
            await UntilAsync(() => false, 14); // Uma decisão completa, para o valor desta cena.
            var typed = boost.State.Advice;
            Expect(typed is >= 78 and <= 92 && page.Command == $"fps_max {typed}", $"O comando sugerido não corresponde à cena: {page.Command}, {boost.State}");
            File.WriteAllText(file + ".console", typed.ToString(CultureInfo.InvariantCulture));
            await UntilAsync(() => page.Command.Length == 0 && boost.State.Status == "Estável", 40);
            _measures["gpu_pelo_jogo"] = $"{typed} FPS sugeridos, {page.Fps} FPS medidos, placa em {page.Gpu}";
            Expect(page.Command.Length == 0 && boost.State.Status == "Estável", $"Com o limite do jogo em vigor, a página continuou pedindo: {boost.State}, {page.Command}");
            await CloseAsync();
            Expect(boost.State.Status == "Esperando o CS2" && driver.Own == FileLimiter.Original, $"Um limite que não funciona foi gravado de novo: {boost.State}, {driver.Own}");
            boost.Manager.Set(cs2.Installation!.Executable, 90); // Para desfazer pelo T9Recovery.

            // Pelo T9Recovery, como o usuário faria.
            app.Model.Navigate("Recovery");
            var recovery = (RecoveryViewModel)app.Model.Page;
            var row = recovery.Changes.FirstOrDefault(c => c.Change.Kind == ChangeKind.Gpu);
            Expect(row is not null, "O limite de FPS não aparece no T9Recovery.");
            if (row is not null) await recovery.RevertCommand.ExecuteAsync(row);
            Expect(driver.Own == FileLimiter.Original && !boost.Settings.Enabled && recovery.Changes.All(c => c.Change.Kind != ChangeKind.Gpu), $"O T9Recovery não devolveu o limite: {driver.Own}");
        }
        finally
        {
            driver.Fails = false;
            if (game is not null) await CloseAsync();
            await boost.RestoreAsync();
            boost.Announced -= Heard;
            boost.Use(new NvidiaLimiter());
            (boost.Usage, boost.Options, cs2.Locate, cs2.IsForeground, cs2.Scale) = (usage, options, locate, foreground, scale);
            cs2.Refresh();
        }

        app.Model.Navigate("GpuBoost");
        await Task.Delay(1500);
        _measures["memoria_gpu_boost_mb"] = PrivateMegabytes();
        _measures["cpu_gpu_boost_desligado_percentual"] = await CpuAsync(TimeSpan.FromSeconds(6));
    }
}
