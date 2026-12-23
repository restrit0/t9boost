using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Recovery;

namespace T9Boost.Windows;

public sealed record CleaningReport(bool Simulated, IReadOnlyList<RuleResult> Results, long MeasuredFreeSpaceGain, TimeSpan Duration)
{
    public long Files => Results.Sum(r => r.Removed);
    public long Bytes => Results.Sum(r => r.Bytes);
    public long Skipped => Results.Sum(r => r.Skipped);
}

/// <summary>Une as regras comuns, a Lixeira e as regras administrativas em uma única limpeza registrada no histórico.</summary>
public sealed class CleaningCoordinator(CleaningEngine engine, ElevatedRunner elevated, Journal journal)
{
    public Task<IReadOnlyList<RuleAnalysis>> AnalyzeAsync(PauseGate gate, IProgress<RuleAnalysis>? progress, CancellationToken cancellation) => Task.Run<IReadOnlyList<RuleAnalysis>>(() =>
    {
        var result = new List<RuleAnalysis>();
        foreach (var rule in CleaningCatalog.All)
        {
            cancellation.ThrowIfCancellationRequested();
            var analysis = rule.Method == CleaningMethod.RecycleBin && RecycleBin() is var (items, bytes) ? new RuleAnalysis(rule, items, bytes, null)
                // Sem privilégios essas pastas não podem ser lidas; o tamanho só é conhecido durante a execução autorizada.
                : rule.RequiresElevation && !ElevatedRunner.IsAdministrator ? new RuleAnalysis(rule, 0, 0, null, SizeUnknown: true)
                : engine.Analyze(rule, gate, cancellation);
            result.Add(analysis);
            progress?.Report(analysis);
        }

        return result;
    }, cancellation);

    public async Task<CleaningReport> ExecuteAsync(IReadOnlyList<CleaningRule> rules, bool simulate, PauseGate gate, IProgress<string>? progress, CancellationToken cancellation)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var before = HardwareProbe.Volumes().Sum(v => v.Free);
        var session = journal.BeginSession(OperationKind.Clean, "Limpeza", simulate);
        var results = new List<RuleResult>();
        var cancelled = false;
        try
        {
            foreach (var rule in rules.Where(r => !r.RequiresElevation))
            {
                progress?.Report(rule.Name);
                results.Add(await Task.Run(() => rule.Method == CleaningMethod.RecycleBin ? EmptyRecycleBin(rule, simulate) : engine.Execute(rule, simulate, gate, cancellation, progress), cancellation).ConfigureAwait(false));
            }

            var privileged = rules.Where(r => r.RequiresElevation).ToList();
            if (privileged.Count > 0) results.AddRange(await ExecuteElevatedAsync(privileged, simulate, progress, cancellation).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        var report = new CleaningReport(simulate, results, simulate ? 0 : HardwareProbe.Volumes().Sum(v => v.Free) - before, watch.Elapsed);
        var failed = results.Count(r => r.Failed || r.Message is not null);
        journal.EndSession(session, cancelled ? SessionStatus.Cancelled : failed == 0 ? SessionStatus.Completed : failed == results.Count ? SessionStatus.Failed : SessionStatus.CompletedWithFailures,
            (int)Math.Min(int.MaxValue, report.Files), failed, report.Bytes, simulate ? 0 : report.Bytes,
            string.Join('\n', results.Select(r => $"{CleaningCatalog.Find(r.RuleId)?.Name}: {r.Message ?? $"{Format.Plural(r.Removed, "arquivo", "arquivos")}, {Format.Bytes(r.Bytes)}{(r.Skipped > 0 ? $", {Format.Count(r.Skipped)} em uso ou protegidos" : "")}"}")));
        return report;
    }

    private async Task<IEnumerable<RuleResult>> ExecuteElevatedAsync(List<CleaningRule> rules, bool simulate, IProgress<string>? progress, CancellationToken cancellation)
    {
        try
        {
            var messages = await elevated.RunAsync(ElevatedOperation.Clean, [.. rules.Select(r => r.Id)], simulate, progress, cancellation).ConfigureAwait(false);
            var done = messages.Select(m => m.Rule).OfType<RuleResult>().ToList();
            var error = messages.Select(m => m.Error).FirstOrDefault(m => m is not null) ?? "Sem resposta do processo administrativo";
            return done.Concat(rules.Where(r => done.All(d => d.RuleId != r.Id)).Select(r => new RuleResult(r.Id, 0, 0, 0, error, Failed: true)));
        }
        catch (ElevationDeclinedException e)
        {
            return rules.Select(r => new RuleResult(r.Id, 0, 0, 0, e.Message));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            LocalLog.Error("Limpeza administrativa.", e);
            return rules.Select(r => new RuleResult(r.Id, 0, 0, 0, "Não foi possível executar a etapa administrativa", Failed: true));
        }
    }

    public static unsafe (long Items, long Bytes) RecycleBin()
    {
        var info = new Native.RecycleBinInfo { Size = (uint)sizeof(Native.RecycleBinInfo) };
        return Native.SHQueryRecycleBin(0, ref info) == 0 ? (info.Items, info.Bytes) : (0, 0);
    }

    private static RuleResult EmptyRecycleBin(CleaningRule rule, bool simulate)
    {
        var (items, bytes) = RecycleBin();
        if (simulate || items == 0) return new(rule.Id, items, bytes, 0);
        // Sem confirmação, janela de progresso e som: a confirmação já foi feita no T9Boost.
        var result = Native.SHEmptyRecycleBin(0, 0, 0x7);
        var (left, leftBytes) = RecycleBin();
        return left == 0 ? new(rule.Id, items, bytes, 0) : new(rule.Id, items - left, bytes - leftBytes, left, result == 0 ? null : "O Windows não conseguiu esvaziar toda a Lixeira", Failed: result != 0);
    }
}
