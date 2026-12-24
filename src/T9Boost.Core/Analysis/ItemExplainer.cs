using System.Text.RegularExpressions;
using T9Boost.Core.Common;
using T9Boost.Core.Files;
using T9Boost.Core.Programs;

namespace T9Boost.Core.Analysis;

/// <summary>Explica cada item em linguagem simples. Só afirma o que o nome, o tipo ou o Windows comprovam.</summary>
public static partial class ItemExplainer
{
    public const string FileRecovery = "Sim, se você guardar na quarentena. Se apagar de vez, não.";

    public static Explanation OldFile(OldFileCandidate f, DateTime nowUtc)
    {
        if (f.Category == FileCategory.EmptyFolder)
            return new("Pasta vazia.", $"Sem alterações há {Format.Age(f.LastEvidenceUtc, nowUtc)}.", "Nenhum arquivo é perdido: não há nada dentro dela.", "Sim, pelo T9Recovery, se for para a quarentena.");
        var caveat = f.AccessedUtc is null ? " Este Windows não registra quando um arquivo é apenas aberto." : "";
        return new(Identify(f.Name, f.Category), $"Sem sinal de uso há {Format.Age(f.LastEvidenceUtc, nowUtc)}.{caveat}", Consequence(f.Name, f.Category), FileRecovery);
    }

    public static Explanation LargeFile(LargeFile f, ProtectionVerdict verdict, DateTime nowUtc)
    {
        var category = FileKinds.Classify(f.Path);
        var changed = $"Alterado pela última vez há {Format.Age(f.ModifiedUtc, nowUtc)}.".Replace("há hoje", "hoje", StringComparison.Ordinal);
        return verdict.IsProtected
            ? new(null, $"{verdict.Detail}. {changed}", "O T9Boost não mexe neste arquivo. Ele aparece só para você saber o que ocupa espaço.", "Não se aplica.")
            : new(Identify(Path.GetFileName(f.Path), category), $"{changed} Está aqui pelo tamanho, não por falta de uso.", Consequence(Path.GetFileName(f.Path), category), FileRecovery);
    }

    public static Explanation Duplicate(DuplicateFile f, DuplicateGroup group)
    {
        var other = group.Files.First(o => o.Path != f.Path);
        return new(Identify(Path.GetFileName(f.Path), FileKinds.Classify(f.Path)), $"Conteúdo idêntico ao de {other.Path}{(group.Files.Count > 2 ? $" e a mais {Format.Plural(group.Files.Count - 2, "cópia", "cópias")}" : "")}.",
            "Uma cópia sempre fica no computador. Um programa que abra este caminho exato deixará de encontrar o arquivo.", FileRecovery);
    }

    public static Explanation Residue(DevelopmentResidue r, DateTime nowUtc)
    {
        var activity = r.LastActivityUtc is { } last ? $"O projeto {r.ProjectName} não muda há {Format.Age(last, nowUtc)}." : $"Não foi possível saber quando o projeto {r.ProjectName} mudou pela última vez.";
        return new($"{r.Kind}.", r.Refusal is null ? activity : $"{r.Refusal}.", "O código e os arquivos do projeto não são tocados. " + (r.Restore.Length > 0 ? $"Para voltar a trabalhar nele, rode \"{r.Restore}\" na pasta do projeto." : "A pasta é recriada quando você rodar o projeto."),
            r.Restore.Length > 0 ? $"Não fica guardado: é baixado ou compilado de novo com \"{r.Restore}\"." : "Não fica guardado: é gerado de novo pelo projeto.");
    }

    public static Explanation Program(ProgramAssessment a, DateTime nowUtc)
    {
        var last = a.LastUsedUtc is { } used ? $"Última abertura registrada pelo Windows: {Format.Date(used)}." : null;
        var why = a.Use switch
        {
            ProgramUse.Active => "Está aberto agora ou abre com o Windows.",
            ProgramUse.Essential => "Outros programas ou o seu hardware dependem dele.",
            ProgramUse.Unknown => "O Windows não tem registro de abertura, o que não prova falta de uso. Decida pelo que você conhece.",
            _ => last ?? "",
        };
        return new(a.Purpose is null ? null : a.Purpose + ".", why,
            a.Use == ProgramUse.Essential ? "Remover pode fazer outros programas ou componentes pararem de funcionar." : "O programa sai pelo desinstalador oficial dele. Os seus projetos e documentos não são apagados pelo T9Boost.",
            "É preciso instalar de novo.");
    }

    private static string? Identify(string name, FileCategory category) => category switch
    {
        FileCategory.DiskImage when WindowsImage().Match(name) is { Success: true } m => $"Imagem de instalação do Windows {m.Groups[1].Value}.",
        FileCategory.DiskImage when LinuxImage().IsMatch(name) => "Imagem de instalação do Linux.",
        FileCategory.DiskImage => "Imagem de disco.",
        FileCategory.Installer when FileKinds.LooksLikeInstaller(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) => "Instalador de programa.",
        FileCategory.Installer => "Executável avulso. Pode ser um programa que roda sem instalar.",
        FileCategory.Archive => "Arquivo compactado.",
        FileCategory.Recording when name.EndsWith(".dem", StringComparison.OrdinalIgnoreCase) => "Gravação de partida (demo).",
        FileCategory.Recording => "Gravação de tela ou de jogo.",
        FileCategory.Export => "Vídeo exportado de um projeto.",
        FileCategory.Video => "Vídeo.",
        FileCategory.Image => "Imagem.",
        FileCategory.Audio => "Áudio.",
        FileCategory.Document => "Documento.",
        FileCategory.IncompleteDownload => "Download que não terminou.",
        FileCategory.Temporary => "Arquivo temporário ou de registro.",
        FileCategory.Development => "Arquivo de código ou de desenvolvimento.",
        FileCategory.Application => "Parte de um programa.",
        _ => null,
    };

    private static string Consequence(string name, FileCategory category) => category switch
    {
        FileCategory.DiskImage => "Só faz falta se você for instalar ou abrir essa imagem de novo.",
        FileCategory.Installer when FileKinds.LooksLikeInstaller(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) => "O programa já instalado continua funcionando. Para instalar de novo, será preciso baixar outra vez.",
        FileCategory.Installer => "Se for um programa que roda sem instalar, ele deixa de abrir.",
        FileCategory.Archive => "O que já foi extraído continua no computador. Confira se você extraiu tudo.",
        FileCategory.IncompleteDownload => "Um download incompleto não abre. Para ter o arquivo, baixe de novo.",
        FileCategory.Temporary => "Costuma ser descartável. Se veio de um programa, ele pode criar outro.",
        FileCategory.Recording or FileCategory.Export or FileCategory.Video or FileCategory.Image or FileCategory.Audio or FileCategory.Document => "É um arquivo seu: sem outra cópia, não dá para recriar.",
        _ => "Não dá para saber quem usa este arquivo. Abra ou veja a pasta antes de decidir.",
    };

    [GeneratedRegex(@"win(?:dows)?[ _.-]*(1[01]|[78])(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsImage();

    [GeneratedRegex(@"ubuntu|debian|fedora|linux|mint|manjaro|kali", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinuxImage();
}
