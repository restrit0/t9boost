using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace T9Boost.Core.Files;

public enum FileCategory
{
    Installer,
    Archive,
    DiskImage,
    Recording,
    Video,
    Image,
    Audio,
    Document,
    Export,
    IncompleteDownload,
    Temporary,
    EmptyFolder,
    Application,
    Development,
    System,
    Other,
}

/// <summary>Classificação de arquivos por extensão, nome e localização.</summary>
public static partial class FileKinds
{
    private static readonly FrozenDictionary<string, FileCategory> ByExtension = Build(
        (FileCategory.Archive, ".zip .rar .7z .tar .gz .tgz .bz2 .xz .zst .cab .arj .lzh"),
        (FileCategory.DiskImage, ".iso .img .nrg .mdf .cue .dmg"),
        (FileCategory.Video, ".mp4 .mkv .avi .mov .wmv .flv .webm .m4v .mpg .mpeg .3gp .ts .mts .m2ts .vob .mxf .dem"),
        (FileCategory.Image, ".jpg .jpeg .png .gif .bmp .webp .tif .tiff .heic .heif .avif .svg .ico .raw .cr2 .cr3 .nef .arw .dng .orf .rw2"),
        (FileCategory.Audio, ".mp3 .wav .flac .aac .ogg .m4a .wma .opus .aif .aiff .mid"),
        (FileCategory.Document, ".pdf .doc .docx .xls .xlsx .xlsm .ppt .pptx .odt .ods .odp .rtf .txt .csv .md .epub .mobi .pages .numbers"),
        (FileCategory.IncompleteDownload, ".crdownload .part .partial .download .opdownload .!ut .aria2"),
        (FileCategory.Temporary, ".tmp .temp .old .chk .dmp .etl .log"),
        (FileCategory.Installer, ".msi .msix .msixbundle .appx .appxbundle .msu .msp .apk"),
        (FileCategory.Application, ".exe .dll .sys .ocx .com .scr .cpl .node .pak .asar"),
        (FileCategory.Development, ".cs .js .mjs .ts .tsx .jsx .py .java .c .cpp .h .hpp .go .rs .php .rb .html .css .scss .sh .ps1 .bat .cmd .lua .vue .map .obj .lib .pdb .class .jar .wasm"));

    public static string Label(this FileCategory category) => category switch
    {
        FileCategory.Installer => "Instaladores",
        FileCategory.Archive => "Compactados (ZIP, RAR...)",
        FileCategory.DiskImage => "Imagens de disco (ISO)",
        FileCategory.Recording => "Gravações de tela e jogos",
        FileCategory.Video => "Vídeos",
        FileCategory.Image => "Imagens",
        FileCategory.Audio => "Áudio",
        FileCategory.Document => "Documentos",
        FileCategory.Export => "Exportações",
        FileCategory.IncompleteDownload => "Downloads incompletos",
        FileCategory.Temporary => "Temporários e logs",
        FileCategory.EmptyFolder => "Pastas vazias",
        FileCategory.Application => "Aplicativos e bibliotecas",
        FileCategory.Development => "Desenvolvimento",
        FileCategory.System => "Sistema",
        _ => "Outros",
    };

    public static FileCategory FromExtension(string name)
    {
        var extension = Path.GetExtension(name);
        return ByExtension.TryGetValue(extension, out var category) ? category : FileCategory.Other;
    }

    /// <summary>Classificação de um arquivo pessoal, considerando nome e pasta além da extensão.</summary>
    public static FileCategory Classify(string path)
    {
        var name = Path.GetFileName(path);
        var category = FromExtension(name);
        // Em pastas pessoais, ".ts" costuma ser código (TypeScript) ou vídeo; a extensão sozinha não decide.
        if (category == FileCategory.Application && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return FileCategory.Installer;
        if (category == FileCategory.Video)
        {
            var folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
            if (RecordingFolder().IsMatch(folder) || RecordingName().IsMatch(name)) return FileCategory.Recording;
            if (ExportFolder().IsMatch(folder)) return FileCategory.Export;
        }

        return category;
    }

    public static bool LooksLikeInstaller(string name) => InstallerName().IsMatch(Path.GetFileNameWithoutExtension(name));

    private static FrozenDictionary<string, FileCategory> Build(params (FileCategory Category, string Extensions)[] groups)
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        foreach (var (category, extensions) in groups)
            foreach (var extension in extensions.Split(' ')) map.TryAdd(extension, category);
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^(captures|capturas|recordings|gravações|gravacoes|obs|medal|shadowplay|replays|clips|clipes|screen recordings|gravações de tela)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecordingFolder();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2}[ _]\d{2}-\d{2}-\d{2}|gravação|gravacao|screen ?recording|replay )|\d{4}\.\d{2}\.\d{2} - \d{2}\.\d{2}\.\d{2}|\.dem$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecordingName();

    [GeneratedRegex(@"^(exports?|exportações|exportacoes|exportados|renders?|renderizados|output|saída|saida)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExportFolder();

    [GeneratedRegex(@"setup|install|instala|update|driver|redist|x64|x86|win(32|64)|_v?\d+\.\d+|-v?\d+\.\d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallerName();
}
