using T9Boost.Core.Cleaning;
using T9Boost.Core.Common;
using T9Boost.Core.Diagnostics;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;

namespace T9Boost.Core.Analysis;

/// <summary>Transforma o que cada motor encontrou em itens com a mesma forma.</summary>
public static class AnalysisComposer
{
    public const long LargeFileThreshold = 100L << 20;
    public const long HeavyApplication = 300L << 20;

    public static AnalysisItem? Cleaning(RuleAnalysis a, CleaningEnvironment environment, bool selected)
    {
        if ((a.Files == 0 || a.Bytes == 0) && !a.SizeUnknown) return null;
        var rule = a.Rule;
        var folders = rule.Targets(environment).Select(t => t.Directory).Distinct(PathGuard.Comparer).ToList();
        return new(() => new(null, rule.Description,
            rule.Risk == CleaningRisk.Safe ? "O Windows ou o programa recria o que precisar. Seus arquivos e contas não são tocados." : "Leia a descrição acima: a limpeza é segura, mas tem um custo.",
            rule.Method == CleaningMethod.RecycleBin ? "Não. O que sair da Lixeira não volta." : "Não fica guardado, porque é descartável."))
        {
            Id = "limpeza:" + rule.Id, Category = AnalysisCategory.Cleaning, Name = rule.Name, Kind = rule.Risk == CleaningRisk.Safe ? "Descartável" : "Opcional",
            Location = folders.Count switch { 0 => "", 1 => folders[0], _ => $"{folders[0]} e mais {folders.Count - 1}" },
            Size = a.Bytes, SizeUnknown = a.SizeUnknown, Safety = rule.Risk == CleaningRisk.Safe ? SafetyClass.Safe : SafetyClass.Review, Actions = ItemActions.Delete, Refusal = a.Blocked,
            Preselected = selected && a.CanRun, Source = rule,
            Details = [.. new[] { ("Arquivos", a.SizeUnknown ? "Contados após a autorização de administrador" : Format.Count(a.Files)) }.Concat(folders.Select(f => ("Pasta", f)))],
        };
    }

    public static AnalysisItem OldFile(OldFileCandidate f, bool canTransfer, DateTime nowUtc) => new(() => ItemExplainer.OldFile(f, nowUtc))
    {
        Id = f.Path, Category = AnalysisCategory.OldFiles, Name = f.Name, Location = f.Directory, Kind = f.Category.Label(), Size = f.Size, Safety = SafetyClass.Review,
        Actions = f.Category == FileCategory.EmptyFolder ? ItemActions.ShowInFolder | ItemActions.Delete | ItemActions.Exclude : canTransfer ? ItemActions.PersonalFile : ItemActions.PersonalFile & ~ItemActions.Transfer,
        ModifiedUtc = f.ModifiedUtc, AccessedUtc = f.AccessedUtc, LastEvidenceUtc = f.LastEvidenceUtc, Picture = f.Path, Source = f,
    };

    public static IEnumerable<AnalysisItem> Duplicates(DuplicateGroup group) => group.Files.Select(f => new AnalysisItem(() => ItemExplainer.Duplicate(f, group))
    {
        Id = f.Path, Category = AnalysisCategory.Duplicates, Name = Path.GetFileName(f.Path), Location = Path.GetDirectoryName(f.Path) ?? "", Kind = FileKinds.Classify(f.Path).Label(), Size = f.Size,
        Safety = SafetyClass.Review, Actions = ItemActions.PersonalFile & ~ItemActions.Transfer, ModifiedUtc = f.ModifiedUtc, LastEvidenceUtc = f.ModifiedUtc > f.CreatedUtc ? f.ModifiedUtc : f.CreatedUtc,
        Picture = f.Path, Group = group, Source = f,
    });

    public static AnalysisItem LargeFile(LargeFile f, ProtectionVerdict verdict, bool canTransfer, DateTime nowUtc) => new(() => ItemExplainer.LargeFile(f, verdict, nowUtc))
    {
        Id = f.Path, Category = AnalysisCategory.LargeFiles, Name = Path.GetFileName(f.Path), Location = Path.GetDirectoryName(f.Path) ?? "", Kind = FileKinds.Classify(f.Path).Label(), Size = f.Size,
        Safety = verdict.IsProtected ? SafetyClass.Protected : SafetyClass.Review, Refusal = verdict.IsProtected ? verdict.Detail : null, IsOpportunity = !verdict.IsProtected,
        Actions = verdict.IsProtected ? ItemActions.ShowInFolder : canTransfer ? ItemActions.PersonalFile : ItemActions.PersonalFile & ~ItemActions.Transfer,
        ModifiedUtc = f.ModifiedUtc, LastEvidenceUtc = f.ModifiedUtc, Picture = f.Path, Source = f,
    };

    public static AnalysisItem Residue(DevelopmentResidue r, DateTime nowUtc) => new(() => ItemExplainer.Residue(r, nowUtc))
    {
        Id = r.Path, Category = AnalysisCategory.Development, Name = $"{Path.GetFileName(r.Path)} de {r.ProjectName}", Location = r.Project, Kind = r.Kind, Size = r.Size,
        Safety = r.Refusal is null ? SafetyClass.Review : SafetyClass.Protected, Refusal = r.Refusal, IsOpportunity = r.Refusal is null, Actions = ItemActions.ShowInFolder | ItemActions.Delete | ItemActions.Exclude,
        LastEvidenceUtc = r.LastActivityUtc, Picture = r.Path, Source = r, Details = [("Projeto", r.Project), ("Última alteração no projeto", Format.Date(r.LastActivityUtc))],
    };

    public static AnalysisItem Program(ProgramAssessment a, long? measured, DateTime nowUtc)
    {
        var p = a.Program;
        var refusal = a.Use == ProgramUse.Essential ? "Essencial para o Windows, o hardware ou outros programas" : p.Uninstaller.Length == 0 ? "O programa não registrou um desinstalador" : null;
        return new(() => ItemExplainer.Program(a, nowUtc))
        {
            Id = "programa:" + p.Id, Category = AnalysisCategory.Programs, Name = p.Name, Location = p.Location ?? "", Kind = a.Label, Size = measured ?? p.Size ?? 0, SizeUnknown = measured is null && p.Size is null,
            Safety = a.Use == ProgramUse.Essential ? SafetyClass.Protected : SafetyClass.Review, Refusal = refusal, IsOpportunity = a.IsRarelyUsed && refusal is null,
            Actions = ItemActions.Uninstall | (p.Location is null ? 0 : ItemActions.ShowInFolder), LastEvidenceUtc = a.LastUsedUtc, Picture = p.Icon, Source = a,
            Details = [("Fabricante", Text(p.Publisher)), ("Versão", Text(p.Version)), ("Instalado em", Format.Date(p.InstalledUtc)), ("Última abertura registrada", a.LastUsedUtc is null ? "Sem registro" : Format.Date(a.LastUsedUtc))],
        };
        static string Text(string value) => value.Length == 0 ? "Não informado" : value;
    }

    public static AnalysisItem Startup(StartupEntry e, string? executable, string? friendlyName) => new(() => new(
        ProgramCatalog.PurposeOf(friendlyName ?? e.Name) is { } purpose ? purpose + "." : null, "Abre sozinho toda vez que o Windows inicia.",
        "O programa continua instalado e abre normalmente quando você clicar nele. Só deixa de abrir sozinho.", "Sim, a qualquer momento, em T9Recovery."))
    {
        Id = $"inicio:{e.Source}:{e.Name}", Category = AnalysisCategory.Startup, Name = friendlyName ?? e.Name, Location = executable ?? e.Command, Kind = e.PerUser ? "Só para você" : "Todos os usuários",
        Safety = SafetyClass.Review, Actions = e.PerUser ? ItemActions.Disable : ItemActions.Resolve, Picture = executable, Source = e, Details = [("Comando", e.Command), ("Origem", e.Source)],
    };

    public static AnalysisItem Application(AppUsage a) => new(() => new(
        ProgramCatalog.PurposeOf(a.Name) is { } purpose ? purpose + "." : null, $"Usa {Format.Bytes(a.PrivateBytes)} de memória agora, em {Format.Plural(a.Processes, "processo", "processos")}.",
        "O T9Boost pede para o programa fechar, como clicar no X. Se houver algo não salvo, o próprio programa pergunta.", "Sim, é só abrir o programa de novo."))
    {
        Id = "app:" + a.Path, Category = AnalysisCategory.Memory, Name = a.Name, Location = a.Path ?? "", Kind = "Aberto agora", Size = a.PrivateBytes, Safety = SafetyClass.Review, Actions = ItemActions.Close, Picture = a.Path, Source = a,
    };

    public static AnalysisItem Finding(Finding f) => new(() => new(null, $"{f.Evidence} {f.Impact}", f.Recommendation, "Nada é alterado sem você."))
    {
        Id = "saude:" + f.Id, Category = AnalysisCategory.Health, Name = f.Title, Kind = f.Certainty == Certainty.Confirmed ? "Confirmado" : "Possível causa", Safety = SafetyClass.Review,
        Actions = f.Action is null ? ItemActions.None : ItemActions.Resolve, Source = f, Details = [("Área", f.Area)],
    };
}
