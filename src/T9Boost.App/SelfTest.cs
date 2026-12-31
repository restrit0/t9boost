using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using T9Boost.App.Services;
using T9Boost.App.ViewModels;
using T9Boost.Core.Common;

namespace T9Boost.App;

/// <summary>
/// Verificação automática da interface real, usada pela integração contínua: percorre todas as páginas nos dois temas,
/// registra falhas de vinculação, executa um ciclo completo com arquivos descartáveis e mede o consumo do processo.
/// Só opera dentro da pasta informada e exige um diretório de dados isolado.
/// </summary>
internal sealed partial class SelfTest(App app, AppServices services, string output)
{
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, object> _measures = [];
    private string _step = "abertura";

    /// <summary>O que falhar antes de uma espera sem fim precisa aparecer no relatório, e não só o tempo esgotado.</summary>
    private void GiveUp()
    {
        LocalLog.Error($"O autoteste parou em: {_step}.");
        var result = JsonSerializer.Serialize(new { aprovado = false, problemas = _problems.ToArray().Append($"O autoteste parou em: {_step}."), medidas = new Dictionary<string, object>(_measures) }, Indented);
        File.WriteAllText(Path.Combine(output, "resultado.json"), result);
        CaptureScreen("parou-aqui");
        Environment.Exit(3);
    }

    private void Step(string name)
    {
        _step = name;
        LocalLog.Info($"Autoteste, etapa: {name}");
    }

    /// <summary>
    /// Tudo o que o autoteste confere, na ordem em que roda. O pipeline pode dividir os grupos entre máquinas; sem grupo, roda tudo. O consumo
    /// é medido no fim de cada grupo, depois do uso.
    /// </summary>
    private (string Group, string Name, Func<Task> Run)[] Steps =>
    [
        ("paginas", "páginas", () => PagesAsync("escuro")), ("paginas", "análise", AnalysisAsync), ("paginas", "ciclo de arquivos", CycleAsync),
        ("cpu", "CPU Boost", CpuBoostAsync), ("cs2", "CS2 Boost", Cs2BoostAsync), ("cs2", "GPU Boost", GpuBoostAsync), ("cpu", "Fan Boost", FanBoostAsync),
        ("painel", "painel", OverlayAsync),
        ("personalizacao", "widgets", WidgetsAsync), ("personalizacao", "cursor", CursorsAsync), ("personalizacao", "ícones", IconsAsync),
        ("cpu", "leituras da CPU", CpuReadingsAsync), ("cpu", "leituras das ventoinhas", FanReadingsAsync), ("paginas", "tema claro", LightAsync),
        ("", "consumo", MeasureAsync),
    ];

    private async Task LightAsync()
    {
        services.Settings.Update(s => s with { LightTheme = true });
        Resize(app.Window!.MinWidth, app.Window.MinHeight);
        await PagesAsync("claro");
        services.Settings.Update(s => s with { LightTheme = false });
    }

    /// <param name="group">Um dos grupos de <see cref="Steps"/>, "menu" para o menu Iniciar ou nulo para tudo, menos o menu, que tem as próprias máquinas.</param>
    public async Task RunAsync(string? group)
    {
        // Em outra linha de execução: funciona também com a interface travada.
        using var limit = new Timer(_ => GiveUp(), null, TimeSpan.FromMinutes(20), Timeout.InfiniteTimeSpan);
        try
        {
            if (Environment.GetEnvironmentVariable("T9BOOST_DATA") is not { Length: > 0 }) throw new InvalidOperationException("O autoteste exige T9BOOST_DATA apontando para uma pasta descartável.");
            Directory.CreateDirectory(output);
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new Collector(_problems));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
            _measures["abertura_ms"] = await OpenAsync();
            Capture("00-boas-vindas");
            await PrepareAsync();
            if (group == "menu")
            {
                Step("menu Iniciar");
                await StartMenuAsync();
                return;
            }

            var groups = group?.Split(',');
            if (groups?.FirstOrDefault(g => g.Length == 0 || Steps.All(s => s.Group != g)) is { } unknown) throw new ArgumentException("Grupo de testes desconhecido: " + unknown);
            Resize(1440, 900);
            foreach (var step in Steps.Where(s => groups is null || groups.Contains(s.Group) || s.Group.Length == 0))
            {
                Step(step.Name);
                var clock = Stopwatch.StartNew();
                await step.Run();
                _measures[$"duracao_{step.Name.Replace(' ', '_')}_s"] = (int)clock.Elapsed.TotalSeconds;
            }
        }
        catch (Exception e)
        {
            _problems.Add(e.ToString());
        }
        finally
        {
            var result = JsonSerializer.Serialize(new { aprovado = _problems.Count == 0, problemas = _problems, medidas = _measures }, Indented);
            await File.WriteAllTextAsync(Path.Combine(output, "resultado.json"), result);
            app.Shutdown(_problems.Count == 0 ? 0 : 2);
        }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private async Task<long> OpenAsync()
    {
        var rendered = new TaskCompletionSource();
        app.ShowWindow();
        app.Window!.ContentRendered += (_, _) => rendered.TrySetResult();
        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        return (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
    }

    /// <summary>Conclui a primeira utilização apontando tudo para a pasta do teste.</summary>
    private async Task PrepareAsync()
    {
        var personal = Path.Combine(output, "arquivos");
        Directory.CreateDirectory(personal);
        foreach (var (name, size) in new[] { ("instalador-antigo-setup.exe", 3_000_000), ("video antigo.mp4", 5_000_000), ("pacote.zip", 2_000_000), ("copia de pacote.zip", 2_000_000) })
        {
            var file = Path.Combine(personal, name);
            var content = new byte[size];
            new Random(size).NextBytes(content);
            await File.WriteAllBytesAsync(file, content);
            var old = DateTime.UtcNow.AddMonths(-14);
            File.SetCreationTimeUtc(file, old);
            File.SetLastWriteTimeUtc(file, old);
            File.SetLastAccessTimeUtc(file, old);
        }

        var onboarding = app.Model.Onboarding ?? throw new InvalidOperationException("A primeira utilização não foi oferecida.");
        onboarding.Quarantine = Path.Combine(output, "quarentena");
        onboarding.FinishCommand.Execute(null);
        if (app.Model.Onboarding is not null) throw new InvalidOperationException("A primeira utilização não foi concluída.");
        services.Settings.Update(s => s with { AuthorizedFolders = [personal], UpdateMode = Core.Persistence.UpdateMode.Manual });
    }

    /// <summary>As páginas são vistas em tamanho comum e no menor tamanho permitido.</summary>
    private void Resize(double width, double height)
    {
        app.Window!.Left = app.Window.Top = 0;
        app.Window.Width = width;
        app.Window.Height = height;
    }

    private async Task PagesAsync(string theme)
    {
        var index = 1;
        foreach (var item in app.Model.Items)
        {
            app.Model.Navigate(item.Key);
            if (item.Page is UpdatesViewModel updates) updates.Available = SampleRelease;
            await IdleAsync(item.Page);
            await Task.Delay(1300);
            Capture($"{theme}-{index++:00}-{item.Key}");
        }
    }

    /// <summary>Exemplo para conferir a formatação das notas. Nenhum endereço é acessado.</summary>
    private static readonly Core.Updates.ReleaseInfo SampleRelease = new(AppServices.Version, "Exemplo do autoteste",
        "**Título de seção**\n\n- **Destaque**: texto comum com **outro destaque** no meio e uma linha longa o bastante para quebrar e mostrar que a continuação fica alinhada com o texto, e não com o marcador.\n- Atalho `Ctrl+Shift+F10` e **Configurações > Painel flutuante**.\n\nParágrafo final.",
        DateTime.UtcNow, new("https://localhost/"), new("https://localhost/"), new("https://localhost/"), new("https://localhost/"));

    /// <summary>Análise, quarentena, desfazer e duplicatas pelos mesmos comandos que os botões usam.</summary>
    private async Task CycleAsync()
    {
        var personal = services.Settings.Current.AuthorizedFolders[0];
        var before = Directory.GetFiles(personal).ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));

        app.Model.Navigate("OldFiles");
        var old = (OldFilesViewModel)app.Model.Page;
        await old.ScanCommand.ExecuteAsync(null);
        Expect(old.Rows.Count == before.Count, $"Análise encontrou {old.Rows.Count} de {before.Count} arquivos.");
        old.AllVisibleSelected = true;
        old.Focused = old.Rows.FirstOrDefault();
        await Task.Delay(800);
        Capture("ciclo-1-arquivos-antigos");
        var move = old.QuarantineCommand.ExecuteAsync(null);
        await Task.Delay(600);
        Capture("ciclo-2-confirmacao");
        app.Model.AnswerCommand.Execute("true");
        await move;
        Expect(Directory.GetFiles(personal).Length == 0, "Os arquivos não foram para a quarentena.");

        app.Model.Navigate("Quarantine");
        await Task.Delay(500);
        Capture("ciclo-3-quarentena");
        app.Model.Navigate("Recovery");
        var recovery = (RecoveryViewModel)app.Model.Page;
        await Task.Delay(500);
        Capture("ciclo-4-recovery");
        var restore = recovery.RestoreSessionCommand.ExecuteAsync(null);
        await Task.Delay(300);
        app.Model.AnswerCommand.Execute("true");
        await restore;
        Expect(before.All(f => File.Exists(f.Key) && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f.Key))) == f.Value), "A restauração não devolveu os arquivos intactos.");
        Expect(recovery.Items.Count > 0 && recovery.Items.All(i => !i.CanRestore), "O T9Recovery ainda oferece itens que já foram restaurados.");

        app.Model.Navigate("Storage");
        var storage = (StorageViewModel)app.Model.Page;
        storage.SelectedVolume = storage.Volumes.FirstOrDefault(v => !v.Volume.IsSystem) ?? storage.SelectedVolume;
        await storage.ScanCommand.ExecuteAsync(null);
        await IdleAsync(storage.OldFiles);
        await IdleAsync(storage.Cleaning);
        await Task.Delay(500);
        Capture("ciclo-5-liberar-espaco");
        Expect(storage.Cleaning.IsAnalyzed && storage.OldFiles.TopCategories.Count > 0, "O Armazenamento não mostrou o que pode ser liberado.");
        storage.Tab = "Map";
        await Task.Delay(400);
        Capture("ciclo-5-mapa");
        await FindUnusedAsync(storage, personal, before.Count);
        storage.Tab = "Large";
        await Task.Delay(400);
        Capture("ciclo-6-maiores");
        storage.Tab = "Duplicates";
        await storage.FindDuplicatesCommand.ExecuteAsync(null);
        storage.SelectCopiesCommand.Execute(null);
        await Task.Delay(400);
        Capture("ciclo-7-duplicatas");
        storage.Tab = "Free";
        await DeleteAsync(old, personal, before.Count);
        Expect(storage.Duplicates.Count == 0 || storage.Duplicates.All(d => d.Files.Any(f => !f.IsSelected)), "Todas as cópias de um grupo ficaram selecionadas.");
    }

    /// <summary>Do Armazenamento até a lista: a análise avulsa cobre só a pasta pedida e uma pasta do Windows é recusada.</summary>
    private async Task FindUnusedAsync(StorageViewModel storage, string personal, int total)
    {
        var authorized = services.Settings.Current.AuthorizedFolders;
        await storage.FindUnusedCommand.ExecuteAsync(personal);
        Expect(app.Model.Page == storage.OldFiles && storage.OldFiles.Rows.Count == total, "A busca a partir do mapa não listou os arquivos da pasta.");
        Expect(services.Settings.Current.AuthorizedFolders.SequenceEqual(authorized), "A busca avulsa alterou as pastas autorizadas.");
        app.Model.Navigate("Storage");
        var refused = storage.FindUnusedCommand.ExecuteAsync(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        await Task.Delay(500);
        Expect(app.Model.Dialog?.Title == "Pasta protegida", "A busca aceitou uma pasta protegida.");
        app.Model.AnswerCommand.Execute("true");
        await refused;
        storage.ReviewUnusedCommand.Execute(storage.OldFiles.TopCategories[0]);
        Expect(app.Model.Page == storage.OldFiles && storage.OldFiles.Category == storage.OldFiles.TopCategories[0], "Revisar não abriu a categoria escolhida.");
        storage.OldFiles.ShowCategory(null);
        app.Model.Navigate("Storage");
    }

    /// <summary>A exclusão definitiva precisa atingir somente o item escolhido, e cancelar não pode alterar nada.</summary>
    private async Task DeleteAsync(OldFilesViewModel old, string personal, int total)
    {
        app.Model.Navigate("OldFiles");
        await old.ScanCommand.ExecuteAsync(null);
        var chosen = old.Rows.First(r => r.File.Name == "copia de pacote.zip");
        chosen.IsSelected = true;
        var cancelled = old.DeleteCommand.ExecuteAsync(null);
        await Task.Delay(400);
        Capture("ciclo-8-exclusao");
        app.Model.AnswerCommand.Execute("false");
        await cancelled;
        Expect(File.Exists(chosen.File.Path), "Cancelar a exclusão removeu o arquivo.");
        var delete = old.DeleteCommand.ExecuteAsync(null);
        await Task.Delay(300);
        app.Model.AnswerCommand.Execute("true");
        await delete;
        Expect(!File.Exists(chosen.File.Path) && Directory.GetFiles(personal).Length == total - 1, "A exclusão definitiva não removeu exatamente o arquivo escolhido.");
        app.Model.Navigate("Recovery");
        await Task.Delay(500);
        Capture("ciclo-9-recovery-exclusao");
    }

    private async Task MeasureAsync()
    {
        app.Model.Navigate("Home");
        await IdleAsync(app.Model.Page);
        _measures["memoria_aberta_mb"] = PrivateMegabytes();
        _measures["cpu_aberta_percentual"] = await CpuAsync(TimeSpan.FromSeconds(8));
        app.Window!.Close();
        await Task.Delay(3000);
        _measures["memoria_bandeja_mb"] = PrivateMegabytes();
        _measures["memoria_bandeja_detalhe"] = $"{T9Boost.Windows.OwnMemory.Managed / 1048576.0:0.0} MB do .NET, {Process.GetCurrentProcess().Modules.Count} componentes carregados";
        _measures["cpu_bandeja_percentual"] = await CpuAsync(TimeSpan.FromSeconds(12));
        app.ShowWindow();
        await Task.Delay(1000);
        Expect(app.Window is { IsVisible: true }, "A janela não reabriu a partir da bandeja.");
    }

    private void Expect(bool condition, string problem)
    {
        if (!condition) _problems.Add(problem);
    }

    private static async Task IdleAsync(PageViewModel page)
    {
        var limit = Stopwatch.StartNew();
        do await Task.Delay(100);
        while (page.IsBusy && limit.Elapsed < TimeSpan.FromSeconds(90));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static double PrivateMegabytes()
    {
        using var process = Process.GetCurrentProcess();
        return Math.Round(process.PrivateMemorySize64 / 1048576.0, 1);
    }

    private static async Task<double> CpuAsync(TimeSpan window)
    {
        using var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        await Task.Delay(window);
        process.Refresh();
        return Math.Round(100 * (process.TotalProcessorTime - before).TotalMilliseconds / window.TotalMilliseconds / Environment.ProcessorCount, 2);
    }

    private void Capture(string name)
    {
        if (app.Window is not { } window) return;
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen()) dc.DrawRectangle(window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".jpg"));
        encoder.Save(file);
        LocalLog.Info($"Autoteste: {name}");
    }

    private sealed class Collector(List<string> problems) : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (message is not null && problems.Count < 50) problems.Add("Vinculação: " + message);
        }
    }
}
