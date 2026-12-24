using System.IO;
using T9Boost.App.ViewModels;
using T9Boost.Core.Analysis;
using T9Boost.Core.Recovery;
using T9Boost.Windows;

namespace T9Boost.App;

internal sealed partial class SelfTest
{
    /// <summary>
    /// Central de análise pelos mesmos comandos dos botões. As leituras são reais; tudo o que é apagado ou movido fica em uma pasta descartável.
    /// </summary>
    private async Task AnalysisAsync()
    {
        var root = Path.Combine(output, "analise");
        var personal = Path.Combine(root, "pessoal");
        var project = Path.Combine(root, "projetos", "site-parado");
        var random = new byte[3_000_000];
        new Random(7).NextBytes(random);
        var copyA = Make(Path.Combine(personal, "Fotos da viagem.zip"), random);
        var copyB = Make(Path.Combine(personal, "Fotos da viagem (1).zip"), random);
        var image = Make(Path.Combine(personal, "Windows11.iso"), new byte[4_000_000]);
        var move = Make(Path.Combine(personal, "gravacao antiga.mp4"), [.. random.Reverse()]);
        var large = Make(Path.Combine(personal, "captura grande.bin"), new byte[110 << 20], recent: true);
        Make(Path.Combine(project, "package.json"), "{}"u8.ToArray());
        var source = Make(Path.Combine(project, "index.js"), "codigo"u8.ToArray());
        Make(Path.Combine(project, "node_modules", "pacote", "index.js"), new byte[2 << 20]);

        app.Model.Navigate("Analysis");
        var page = (AnalysisViewModel)app.Model.Page;
        await Task.Delay(300);
        page.CustomizeCommand.Execute(null);
        await Task.Delay(300);
        Capture("analise-1-personalizar");
        var run = page.AnalyzeAsync(new()
        {
            Categories = Enum.GetValues<AnalysisCategory>().ToHashSet(), Folders = [personal], Volumes = [root], CutoffUtc = DateTime.UtcNow.AddMonths(-5), CleaningRules = new HashSet<string> { "user.temp" },
        });
        await Task.Delay(1500);
        if (page.IsAnalyzing)
        {
            page.TogglePauseCommand.Execute(null);
            await Task.Delay(300);
            Capture("analise-2-andamento");
            Expect(page.IsPaused && page.IsAnalyzing, "Pausar não manteve a análise aberta.");
            page.TogglePauseCommand.Execute(null);
        }

        await run;
        await Task.Delay(1500);
        Capture("analise-3-resultado");
        Expect(page.IsResults, "A análise não terminou em um resultado.");
        page.SelectNoneCommand.Execute(null);

        // Só o que está na pasta descartável é usado daqui em diante.
        page.Search = "analise";
        await Task.Delay(500);
        ResultRow Row(string path) => page.Rows.OfType<ResultRow>().Single(r => r.Item.Id == path);
        SectionRow Section(AnalysisCategory category) => page.Rows.OfType<SectionRow>().Single(s => s.Category == category);
        Expect(Row(image).Item.Category == AnalysisCategory.OldFiles && Row(large).Item.Category == AnalysisCategory.LargeFiles, "Um arquivo apareceu na categoria errada.");
        Row(image).IsExpanded = true;
        Section(AnalysisCategory.Duplicates).IsSelected = true;
        await Task.Delay(900);
        Capture("analise-4-detalhes");
        Expect(Row(copyB).IsSelected && !Row(copyA).IsSelected, "A regra não manteve a cópia mais organizada.");
        Row(copyA).IsSelected = true;
        Expect(!Row(copyA).IsSelected, "Foi possível marcar todas as cópias de um arquivo.");
        Row(image).IsSelected = true;
        Row(Path.Combine(project, "node_modules")).IsSelected = true;

        var execute = page.ExecuteCommand.ExecuteAsync(null);
        await Task.Delay(500);
        if (app.Model.Dialog?.Option is { } option) option.IsOn = false;
        else Expect(false, "A confirmação não ofereceu a quarentena.");
        await Task.Delay(200);
        Capture("analise-5-confirmacao");
        app.Model.AnswerCommand.Execute("true");
        await execute;
        await Task.Delay(600);
        Capture("analise-6-relatorio");
        Expect(!File.Exists(copyB) && !File.Exists(image) && !Directory.Exists(Path.Combine(project, "node_modules")), "Os itens escolhidos não foram apagados.");
        Expect(File.Exists(copyA) && File.Exists(source) && File.Exists(large) && File.Exists(move), "Um item que não foi escolhido foi alterado.");
        Expect(page.ReportTitle == "Seu PC foi otimizado!", $"Relatório inesperado: {page.ReportTitle}");

        var destination = Path.Combine(output, "outro-disco");
        Directory.CreateDirectory(destination);
        var transfer = page.TransferToAsync([Row(move)], destination);
        await Task.Delay(300);
        app.Model.AnswerCommand.Execute("true");
        await transfer;
        Expect(!File.Exists(move) && Directory.GetFiles(destination, "*.mp4", SearchOption.AllDirectories).Length == 1, "A transferência não levou o arquivo.");
        var session = services.Journal.Sessions().First(s => s.Kind == OperationKind.Transfer);
        await services.Files.RestoreAsync(services.Journal.SessionItems(session.Id), ConflictPolicy.Skip, false, null, default);
        Expect(File.Exists(move), "A transferência não pôde ser desfeita.");

        page.Search = "";
        await Task.Delay(400);
        page.ToggleAllSectionsCommand.Execute(null);
        await Task.Delay(300);
        Capture("analise-7-categorias");
        page.ToggleAllSectionsCommand.Execute(null);
        _measures["analise_itens"] = page.Rows.Count;

        // As análises seguintes do autoteste contam somente os próprios arquivos.
        Directory.Delete(root, recursive: true);
        Directory.Delete(destination, recursive: true);

        static string Make(string path, byte[] content, bool recent = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
            if (recent) return path;
            var old = DateTime.UtcNow.AddMonths(-14);
            File.SetCreationTimeUtc(path, old);
            File.SetLastWriteTimeUtc(path, old);
            File.SetLastAccessTimeUtc(path, old);
            return path;
        }
    }
}
