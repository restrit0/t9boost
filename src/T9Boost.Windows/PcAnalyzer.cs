using T9Boost.Core.Analysis;
using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;

namespace T9Boost.Windows;

public sealed record AnalysisRequest
{
    public required IReadOnlySet<AnalysisCategory> Categories { get; init; }

    /// <summary>Pastas pessoais onde procurar arquivos sem uso e duplicados.</summary>
    public required IReadOnlyList<string> Folders { get; init; }

    /// <summary>Raízes percorridas por inteiro para encontrar arquivos grandes e resíduos de desenvolvimento.</summary>
    public required IReadOnlyList<string> Volumes { get; init; }
    public required DateTime CutoffUtc { get; init; }
    public required IReadOnlySet<string> CleaningRules { get; init; }
}

/// <param name="Fraction">De 0 a 1 quando dá para medir; nulo quando a quantidade total não é conhecida.</param>
public sealed record AnalysisProgress(string Message, int Step, int Steps, double? Fraction, long Files, long Recoverable, int Found);

/// <param name="Unavailable">Etapas que não puderam ser concluídas.</param>
public sealed record AnalysisOutcome(AnalysisResult Result, SystemSnapshot? Snapshot, IReadOnlyList<string> Roots, long Files, IReadOnlyList<string> Unavailable, TimeSpan Duration);

/// <summary>Uma única análise que reúne os motores existentes. Só lê: nada é alterado aqui.</summary>
public sealed class PcAnalyzer(SystemLocations locations, IFilePlatform platform, CleaningCoordinator cleaning, HardwareProbe hardware, LiveMonitor monitor)
{
    private const long DuplicateMinimum = 1 << 20;

    public async Task<AnalysisOutcome> RunAsync(AnalysisRequest request, ProtectionPolicy policy, PauseGate gate, IProgress<AnalysisProgress>? progress, CancellationToken cancellation)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var now = DateTime.UtcNow;
        var environment = WindowsLocations.CleaningEnvironment(locations);
        var volumes = HardwareProbe.Volumes();
        var system = volumes.FirstOrDefault(v => v.IsSystem)?.Root;
        var other = volumes.Any(v => !v.IsSystem && v.Free > 1L << 30);
        var items = new List<AnalysisItem>();
        var unavailable = new List<string>();
        var maps = new List<FolderNode>();
        SystemSnapshot? snapshot = null;
        long files = 0, recoverable = 0;
        var step = 0;
        bool Wants(params AnalysisCategory[] any) => any.Any(request.Categories.Contains);

        var steps = new List<(string Message, Func<Action<double?, long>, Task> Run)>();
        if (Wants(AnalysisCategory.Cleaning)) steps.Add(("Procurando arquivos desnecessários...", async report =>
        {
            var done = 0;
            var analyses = await cleaning.AnalyzeAsync(gate, new Relay<RuleAnalysis>(_ => report((double)++done / CleaningCatalog.All.Count, 0)), cancellation).ConfigureAwait(false);
            items.AddRange(analyses.Select(a => AnalysisComposer.Cleaning(a, environment, request.CleaningRules.Contains(a.Rule.Id))).OfType<AnalysisItem>());
            files += analyses.Sum(a => a.Files);
        }));
        if (Wants(AnalysisCategory.OldFiles) && request.Folders.Count > 0) steps.Add(("Identificando arquivos antigos...", async report =>
        {
            var result = await new OldFileScanner(policy, platform).ScanAsync(new OldFileScanOptions
            {
                Roots = request.Folders, CutoffUtc = request.CutoffUtc, LastAccessReliable = WindowsLocations.IsLastAccessReliable(), RecentUsage = await RecentFiles.ReadAsync().ConfigureAwait(false),
            }, new Relay<ScanProgress>(p => report(null, p.Files)), gate, cancellation).ConfigureAwait(false);
            files += result.FilesAnalyzed;
            items.AddRange(result.Candidates.Select(c => AnalysisComposer.OldFile(c, other, now)));
        }));
        if (Wants(AnalysisCategory.LargeFiles, AnalysisCategory.Development))
            foreach (var root in OldFileScanner.Deduplicate(request.Volumes))
                steps.Add(($"Verificando o que ocupa espaço em {root}...", report => Map(root, report)));
        if (Wants(AnalysisCategory.Duplicates) && request.Folders.Count > 0) steps.Add(("Procurando arquivos duplicados...", async report =>
        {
            var result = await new DuplicateFinder(policy, platform).FindAsync(request.Folders, DuplicateMinimum, new Relay<ScanProgress>(p => report(null, p.Files)), gate, cancellation).ConfigureAwait(false);
            items.AddRange(result.Groups.SelectMany(AnalysisComposer.Duplicates));
        }));
        if (Wants(AnalysisCategory.Programs)) steps.Add(("Verificando programas instalados...", _ => Programs()));
        if (Wants(AnalysisCategory.Startup)) steps.Add(("Verificando o que abre com o Windows...", _ =>
        {
            foreach (var entry in SystemProbe.Startup().Where(e => e.Enabled && e.Name is not ("T9Boost" or Glass.WindowsInterface.RunName))) 
            {
                var executable = CommandLine.TrySplit(entry.Command, File.Exists, out var file, out var _) ? file : File.Exists(entry.Command) ? entry.Command : null;
                var name = executable is null || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(executable).Equals("Update.exe", StringComparison.OrdinalIgnoreCase) ? entry.Name : GameSignals.NameOf(executable);
                if (!ProgramCatalog.IsEssential(name) && !ProgramCatalog.IsEssential(entry.Name) && (executable is null || !PathGuard.IsInside(executable, locations.WindowsDirectory)))
                    items.Add(AnalysisComposer.Startup(entry, executable, name));
            }

            return Task.CompletedTask;
        }));
        if (Wants(AnalysisCategory.Memory, AnalysisCategory.Health)) steps.Add(("Analisando o desempenho e a saúde dos componentes...", async report =>
        {
            snapshot = await new DiagnosticCollector(hardware, monitor).CollectAsync(TimeSpan.FromSeconds(4), new Relay<(double Fraction, string Step)>(p => report(p.Fraction, 0)), cancellation).ConfigureAwait(false);
            if (Wants(AnalysisCategory.Memory))
                items.AddRange(snapshot.Applications.Where(a => a is { HasWindow: true, Path: not null, PrivateBytes: >= AnalysisComposer.HeavyApplication } && !PathGuard.IsInside(a.Path, locations.WindowsDirectory)
                    && !PathGuard.Comparer.Equals(a.Path, Environment.ProcessPath)).Take(12).Select(AnalysisComposer.Application));
            if (Wants(AnalysisCategory.Health))
                items.AddRange(DiagnosticEngine.Evaluate(snapshot, now).Findings.Where(f => f.Severity != Severity.Information).Select(AnalysisComposer.Finding));
        }));

        foreach (var (message, run) in steps)
        {
            cancellation.ThrowIfCancellationRequested();
            gate.Wait(cancellation);
            step++;
            void Report(double? fraction, long seen) => progress?.Report(new(message, step, steps.Count, fraction, files + seen, recoverable, items.Count));
            Report(null, 0);
            try
            {
                await run(Report).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LocalLog.Error($"Análise: {message}", e);
                unavailable.Add(message.TrimEnd('.'));
            }

            // Cada etapa pode repetir um arquivo já visto; a soma parcial usa a mesma regra do resultado final.
            recoverable = Build().Totals.Recoverable;
        }

        gate.Wait(cancellation);
        progress?.Report(new("Preparando suas recomendações...", steps.Count, steps.Count, null, files, recoverable, items.Count));
        return new(Build(), snapshot, [.. OldFileScanner.Deduplicate(request.Folders.Concat(request.Volumes))], files, unavailable, watch.Elapsed);

        AnalysisResult Build() => AnalysisResult.Create(items, [.. CleaningCatalog.All.SelectMany(r => r.Targets(environment)).Where(t => t.Recursive && !t.Directory.Contains('*')).Select(t => t.Directory).Distinct(PathGuard.Comparer)], other ? system : null);

        async Task Map(string root, Action<double?, long> report)
        {
            // Para um disco inteiro, o espaço ocupado é conhecido e o andamento pode ser medido.
            var used = volumes.FirstOrDefault(v => PathGuard.Comparer.Equals(v.Root, root)) is { } volume ? volume.Total - volume.Free : 0;
            var scan = await new StorageScanner(platform, locations).ScanAsync(root, new Relay<ScanProgress>(p => report(used > 0 ? Math.Min(0.99, (double)p.Bytes / used) : null, p.Files)), gate, cancellation).ConfigureAwait(false);
            files += scan.Root.FileCount;
            maps.Add(scan.Root);
            var check = policy.BeginRevalidation();
            if (Wants(AnalysisCategory.LargeFiles))
                items.AddRange(scan.LargestFiles.Where(f => f.Size >= AnalysisComposer.LargeFileThreshold).Select(f => (File: f, Verdict: check.Check(f.Path)))
                    .Where(f => f.Verdict.Reason != ProtectionReason.UserIgnored).Select(f => AnalysisComposer.LargeFile(f.File, f.Verdict, other, now)));
            if (Wants(AnalysisCategory.Development))
                items.AddRange((await Task.Run(() => DevelopmentResidues.Find(scan.Root, policy, now, cancellation), cancellation).ConfigureAwait(false)).Select(r => AnalysisComposer.Residue(r, now)));
        }

        async Task Programs()
        {
            var launches = await InstalledPrograms.LaunchesAsync().ConfigureAwait(false);
            await Task.Run(() =>
            {
                var startup = SystemProbe.Startup().Where(e => e.Enabled).Select(e => CommandLine.TrySplit(e.Command, File.Exists, out var file, out var _) ? file : null).OfType<string>();
                var active = new ProcessProbe().RunningPaths().Concat(startup).Distinct(PathGuard.Comparer).ToList();
                foreach (var program in InstalledPrograms.Read())
                {
                    var measured = program.Location is { } folder ? maps.Select(m => m.Find(folder)).FirstOrDefault(n => n is not null)?.Size : null;
                    items.Add(AnalysisComposer.Program(ProgramCatalog.Assess(program, launches, active, now), measured, now));
                }
            }, cancellation).ConfigureAwait(false);
        }
    }

    /// <summary>Repassa na mesma thread: quem recebe já limita a frequência.</summary>
    private sealed class Relay<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }
}
