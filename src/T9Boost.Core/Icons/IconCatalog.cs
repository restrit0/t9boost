namespace T9Boost.Core.Icons;

/// <summary>Um valor do registro do próprio usuário. Nome vazio é o valor padrão da chave.</summary>
public sealed record IconSlot(string Key, string Name = "");

public enum DriveKind
{
    Fixed,
    System,
    Removable,
}

/// <summary>O que o T9Boost troca, e por qual desenho. Lista fechada: os ícones dos programas ficam sempre com eles.</summary>
public static class IconCatalog
{
    /// <summary>Aumente quando um desenho mudar: o Windows guarda os ícones pelo caminho, e a pasta leva este número.</summary>
    public const int Revision = 1;

    public const string Classes = @"Software\Classes\", Objects = @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\";
    public const string Trash = "{645FF040-5081-101B-9F08-00AA002F954E}";
    public const string TrashEmpty = "lixeira", TrashFull = "lixeira-cheia";

    /// <summary>Área de trabalho e locais do Explorador, pelos mesmos valores que o painel "Configurações de ícones da área de trabalho" grava.</summary>
    private static readonly (string Icon, string[] Objects)[] Places =
    [
        ("computador", ["{20D04FE0-3AEA-1069-A2D8-08002B30309D}"]),
        ("usuario", ["{59031a47-3f72-44a7-89c5-5595fe6b30ee}"]),
        ("rede", ["{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}"]),
        ("painel", ["{26EE0668-A00A-44D7-9371-BEB064C98683}", "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"]),
        ("inicio", ["{f874310e-b6b7-47dc-bc84-b9e6b38f5903}"]),
        ("area-de-trabalho", ["{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}"]),
    ];

    public static IReadOnlyList<(string Icon, string[] Extensions)> Types { get; } =
    [
        ("texto", [".txt", ".log"]), ("configuracao", [".ini", ".inf"]), ("comandos", [".bat", ".cmd", ".ps1"]), ("sistema", [".dll", ".sys"]), ("compactado", [".zip", ".7z", ".rar", ".cab"]),
        ("imagem", [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif"]), ("audio", [".mp3", ".wav", ".wma", ".m4a", ".flac", ".aac"]), ("video", [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm"]),
        ("codigo", [".xml", ".json", ".css", ".js", ".reg"]),
    ];

    private static readonly HashSet<string> WindowsTypes = new(
        ["txtfile", "inifile", "inffile", "batfile", "cmdfile", "Microsoft.PowerShellScript.1", "dllfile", "sysfile", "CompressedFolder", "ArchiveFolder", "CABFolder", "PBrush", "Paint.Picture", "jpegfile", "pjpegfile", "pngfile", "giffile",
         "TIFImage.Document", "xmlfile", "CSSfile", "JSFile", "regfile"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Todos os desenhos, na ordem em que a página os mostra.</summary>
    public static IReadOnlyList<(string Icon, string Name)> Icons { get; } =
    [
        ("pasta", "Pasta"), ("area-de-trabalho", "Área de Trabalho"), ("documentos", "Documentos"), ("downloads", "Downloads"), ("imagens", "Imagens"), ("musicas", "Músicas"), ("videos", "Vídeos"),
        ("computador", "Este Computador"), ("disco-sistema", "Disco do Windows"), ("disco", "Outros discos"), ("disco-externo", "Pen drive"), (TrashEmpty, "Lixeira vazia"), (TrashFull, "Lixeira cheia"), ("inicio", "Início"), ("usuario", "Sua pasta"),
        ("rede", "Rede"), ("painel", "Painel de Controle"), ("imagem", "Imagem"), ("audio", "Áudio"), ("video", "Vídeo"), ("texto", "Texto"), ("compactado", "Compactado"), ("codigo", "Código"),
        ("configuracao", "Configuração"), ("comandos", "Comandos"), ("sistema", "Sistema"), ("arquivo", "Outros arquivos"),
    ];

    /// <summary>
    /// As pastas, pelos números que o Windows usa na biblioteca de ícones dele (imageres.dll). Não há valor do registro do usuário que as troque:
    /// o desenho é entregue ao Explorador pelo Windows Glass. Pesquisas, Favoritos, Contatos, Links e Jogos Salvos ficam com o da comum.
    /// A 162 é a que o Windows 11 mostra no lugar da 3 quando a pasta tem algo dentro.
    /// </summary>
    public static IReadOnlyList<(int Number, string Icon)> FolderResources { get; } =
        [(3, "pasta"), (4, "pasta"), (18, "pasta"), (108, "musicas"), (112, "documentos"), (113, "imagens"), (115, "pasta"), (162, "pasta"), (181, "pasta"), (183, "area-de-trabalho"), (184, "downloads"), (185, "pasta"), (186, "pasta"), (189, "videos")];

    /// <summary>O Explorador na barra de tarefas. O número dele vem do Windows do usuário.</summary>
    public const string ExplorerIcon = "pasta";

    /// <summary>Bibliotecas só de ícones que o Windows Glass entrega ao Explorador, na pasta dele.</summary>
    public const string FolderLibrary = "pastas.dll", ExplorerLibrary = "explorador.dll";

    /// <summary>Tipos que o próprio Windows registra. Um arquivo que abre em outro programa mostra o ícone desse programa, e continua assim.</summary>
    public static bool IsWindowsType(string type, string? package) =>
        WindowsTypes.Contains(type) || type.StartsWith("WMP11.AssocFile.", StringComparison.OrdinalIgnoreCase) || (type.StartsWith("AppX", StringComparison.Ordinal) && package?.StartsWith("Microsoft.", StringComparison.Ordinal) == true);

    /// <param name="drives">Unidades presentes agora.</param>
    /// <param name="types">Tipo do Windows em que cada extensão abre hoje; ausente quando é de outro programa.</param>
    public static IReadOnlyDictionary<IconSlot, string> Slots(IEnumerable<(char Letter, DriveKind Kind)> drives, Func<string, string?> types)
    {
        var slots = new Dictionary<IconSlot, string>();
        foreach (var (icon, objects) in Places)
            foreach (var id in objects) slots[new($@"{Objects}{id}\DefaultIcon")] = icon;
        slots[new($@"{Objects}{Trash}\DefaultIcon")] = TrashEmpty;
        slots[new($@"{Objects}{Trash}\DefaultIcon", "empty")] = TrashEmpty;
        slots[new($@"{Objects}{Trash}\DefaultIcon", "full")] = TrashFull;
        foreach (var (letter, kind) in drives)
            if (char.IsAsciiLetterUpper(letter)) slots[new($@"{Classes}Applications\Explorer.exe\Drives\{letter}\DefaultIcon")] = kind switch { DriveKind.System => "disco-sistema", DriveKind.Removable => "disco-externo", _ => "disco" };
        foreach (var (icon, extensions) in Types)
            foreach (var type in extensions.Select(types).OfType<string>()) slots.TryAdd(new($@"{Classes}{type}\DefaultIcon"), icon);
        slots[new($@"{Classes}Unknown\DefaultIcon")] = "arquivo";
        return slots;
    }

    /// <summary>O valor que o próprio Windows alterna quando a lixeira enche ou esvazia.</summary>
    public static bool IsTrashState(IconSlot slot) => slot.Name.Length == 0 && slot.Key.Contains(Trash, StringComparison.Ordinal);
}
