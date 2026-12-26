using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Recovery;

namespace T9Boost.Core.Cursors;

/// <summary>De onde vem um estado trocado à parte: de outro estilo ou de um arquivo importado.</summary>
/// <param name="File">Nome do arquivo na pasta de importados do T9Boost.</param>
/// <param name="Label">Nome original, para mostrar.</param>
public sealed record CursorChoice(CursorRole Role, CursorStyle? Style, string? File, string? Label);

public sealed record CursorSettings
{
    /// <summary>A escala do próprio Windows: do 1, com 32 pixels, ao 15, com 256.</summary>
    public const int MinimumSize = 1, MaximumSize = 15;

    public CursorStyle Style { get; init; } = CursorStyle.Windows;

    /// <summary>Nulo mantém o tamanho que já está no Windows.</summary>
    public int? Size { get; init; }
    public IReadOnlyList<CursorChoice> Choices { get; init; } = [];

    public CursorChoice? For(CursorRole role) => Choices.FirstOrDefault(c => c.Role == role);
    public CursorSettings With(CursorRole role, CursorChoice? choice) => this with { Choices = [.. Choices.Where(c => c.Role != role).Concat(choice is null ? [] : [choice]).OrderBy(c => c.Role)] };
    public static int Pixels(int size) => 32 + ((Math.Clamp(size, MinimumSize, MaximumSize) - 1) * 16);
}

/// <param name="Expand">Texto com variáveis, como %SystemRoot%. O tipo é preservado na restauração.</param>
public sealed record CursorValue(string Text, bool Expand);

/// <summary>Tudo o que o T9Boost muda no Windows para trocar o ponteiro. O que está ausente aqui não existe no registro.</summary>
public sealed record CursorState(IReadOnlyDictionary<CursorRole, CursorValue> Files, string? Scheme, int? Source, int? Pixels, int? Size)
{
    public bool Matches(CursorState other) => (Scheme, Source, Pixels, Size) == (other.Scheme, other.Source, other.Pixels, other.Size) && HasFiles(other);
    public bool HasFiles(CursorState other) => CursorRoles.All.All(r => Files.GetValueOrDefault(r) == other.Files.GetValueOrDefault(r));
}

/// <summary>O ponteiro do Windows. As falhas são <see cref="InvalidOperationException"/> com o texto pronto para o usuário.</summary>
public interface ICursorSystem
{
    CursorState Read();
    void Write(CursorState state);

    /// <summary>Pede ao Windows que releia o registro e troque os ponteiros na hora.</summary>
    bool Reload(int pixels);

    /// <summary>O próprio Windows consegue abrir o arquivo.</summary>
    bool CanLoad(string file);
    bool Exists(string file);
}

public enum CursorCondition
{
    Original,
    Applied,

    /// <summary>Outro programa, um tema ou as Configurações do Windows trocaram o ponteiro depois do T9Boost.</summary>
    ChangedOutside,
}

/// <summary>
/// Aplica e desfaz os cursores pelos mesmos valores do registro que o Painel de Controle usa. Nada fica em execução: depois de aplicado, é o
/// próprio Windows que carrega os arquivos, inclusive ao reiniciar. O estado anterior é gravado antes de qualquer mudança.
/// </summary>
public sealed class CursorManager(ICursorSystem system, ChangeStore changes, string directory)
{
    public const string SchemeName = "T9Boost";
    private const string Target = @"HKCU\Control Panel\Cursors";
    private readonly Lock _gate = new();

    private string Imported => Path.Combine(directory, "Importados");

    /// <summary>Os cursores que vêm com o Windows 10 e o 11. Texto e precisão são desenhados por ele, sem arquivo.</summary>
    public static CursorValue WindowsDefault(CursorRole role) => new(role switch
    {
        CursorRole.IBeam or CursorRole.Crosshair => "",
        _ => @"%SystemRoot%\cursors\" + role switch
        {
            CursorRole.Arrow => "aero_arrow.cur", CursorRole.Hand => "aero_link.cur", CursorRole.AppStarting => "aero_working.ani", CursorRole.Wait => "aero_busy.ani", CursorRole.SizeNS => "aero_ns.cur", CursorRole.SizeWE => "aero_ew.cur",
            CursorRole.SizeNWSE => "aero_nwse.cur", CursorRole.SizeNESW => "aero_nesw.cur", CursorRole.SizeAll => "aero_move.cur", CursorRole.No => "aero_unavail.cur", CursorRole.Help => "aero_helpsel.cur", CursorRole.NWPen => "aero_pen.cur",
            CursorRole.UpArrow => "aero_up.cur", CursorRole.Pin => "aero_pin.cur", _ => "aero_person.cur",
        },
    }, Expand: true);

    public (CursorCondition Condition, CursorState Current) Read()
    {
        var current = system.Read();
        return (Recorded() is not { } change ? CursorCondition.Original : Parse(change.Applied) is { } applied && applied.HasFiles(current) ? CursorCondition.Applied : CursorCondition.ChangedOutside, current);
    }

    /// <summary>O arquivo que um estado usaria, criado na hora quando é um desenho do T9Boost. Vazio é o desenho interno do Windows.</summary>
    public CursorValue FileFor(CursorSettings settings, CursorRole role)
    {
        var choice = settings.For(role);
        if (choice?.File is { } name) return new(Path.Combine(Imported, Path.GetFileName(name)), Expand: false);
        var style = choice?.Style ?? settings.Style;
        if (style == CursorStyle.Windows)
        {
            var file = WindowsDefault(role);
            return file.Text.Length == 0 || system.Exists(Environment.ExpandEnvironmentVariables(file.Text)) ? file : new("", Expand: true);
        }

        var folder = Path.Combine(directory, $"{style}-{CursorArt.Revision}");
        var path = Path.Combine(folder, role + (CursorArt.IsAnimated(role) ? ".ani" : ".cur"));
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(folder);
            var pending = $"{path}.{Guid.NewGuid():N}";
            File.WriteAllBytes(pending, CursorArt.Create(style, role));
            File.Move(pending, path, overwrite: true); // Um arquivo pela metade nunca recebe o nome definitivo.
        }

        return new(path, Expand: false);
    }

    /// <summary>Copia um arquivo do usuário para a pasta do T9Boost, depois de conferido. O original não é tocado.</summary>
    public CursorChoice Import(CursorRole role, string file)
    {
        var label = Path.GetFileName(file);
        if (new FileInfo(file).Length > CursorFile.MaximumBytes) throw new InvalidOperationException($"{label} é grande demais para um cursor.");
        var bytes = File.ReadAllBytes(file);
        if (CursorFile.Inspect(bytes) is not { } info) throw new InvalidOperationException($"{label} não é um cursor válido.");
        Directory.CreateDirectory(Imported);
        // O nome vem do conteúdo: importar de novo não duplica, e nada do nome original chega ao disco.
        var name = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))[..24] + (info.Animated ? ".ani" : ".cur");
        var destination = Path.Combine(Imported, name);
        if (!File.Exists(destination)) File.WriteAllBytes(destination, bytes);
        if (!system.CanLoad(destination)) throw new InvalidOperationException($"O Windows não conseguiu abrir {label}.");
        return new(role, null, name, label);
    }

    public void Apply(CursorSettings settings)
    {
        lock (_gate)
        {
            var before = system.Read();
            var files = CursorRoles.All.ToDictionary(r => r, r => FileFor(settings, r));
            foreach (var (role, file) in files)
                if (file.Text.Length > 0 && !system.CanLoad(Environment.ExpandEnvironmentVariables(file.Text))) throw new InvalidOperationException($"O cursor de \"{CursorRoles.NameOf(role)}\" não pôde ser aberto. Escolha outro arquivo. Nada foi alterado.");
            int? pixels = settings.Size is { } size ? CursorSettings.Pixels(size) : before.Pixels;
            var wanted = new CursorState(files, settings is { Style: CursorStyle.Windows, Choices.Count: 0 } ? "" : SchemeName, 1, pixels, settings.Size ?? before.Size);

            // O original é o de antes da primeira troca. Se o ponteiro foi mudado fora daqui, passa a ser essa escolha mais nova.
            var recorded = Recorded();
            var original = recorded is not null && Parse(recorded.Applied) is { } applied && applied.HasFiles(before) && Parse(recorded.Original) is { } first ? first : Clean(before);
            var change = changes.Add(ChangeKind.Cursor, settings.Choices.Count > 0 ? "Personalizado" : NameOf(settings.Style), Target, JsonSerializer.Serialize(original), JsonSerializer.Serialize(wanted));
            if (!Put(wanted))
            {
                var returned = Put(before);
                if (returned) changes.Forget(change.Id);
                throw new InvalidOperationException(returned ? "O Windows não confirmou a troca. O ponteiro anterior foi mantido." : "O Windows não confirmou a troca. Use Restaurar original.");
            }

            if (recorded is not null) changes.Forget(recorded.Id);
        }
    }

    /// <returns>Falso quando não havia nada a desfazer.</returns>
    public bool Restore()
    {
        lock (_gate)
        {
            if (Recorded() is not { } change) return false;
            var original = Parse(change.Original) ?? Clean(system.Read());
            if (!Put(original)) throw new InvalidOperationException("O Windows não confirmou a restauração. Tente de novo ou use Configurações > Bluetooth e dispositivos > Mouse.");
            changes.MarkReverted(change.Id);
            return true;
        }
    }

    public static string NameOf(CursorStyle style) => style switch
    {
        CursorStyle.Windows => "Windows 11", CursorStyle.MacOS => "Estilo macOS", CursorStyle.Dark => "Dark", CursorStyle.Light => "Light", CursorStyle.Minimal => "Minimalista", _ => "T9",
    };

    private bool Put(CursorState state)
    {
        system.Write(state);
        return system.Reload(state.Pixels ?? 32) && system.Read().Matches(state);
    }

    private SettingChange? Recorded() => changes.Active().FirstOrDefault(c => c.Kind == ChangeKind.Cursor);

    /// <summary>Arquivos do próprio T9Boost nunca são o original: sem o registro da mudança, o ponto de volta é o padrão do Windows.</summary>
    private CursorState Clean(CursorState state) => state.Files.Values.Any(f => f.Text.StartsWith(directory, StringComparison.OrdinalIgnoreCase))
        ? new(CursorRoles.All.ToDictionary(r => r, WindowsDefault), "", 0, state.Pixels, state.Size) : state;

    private static CursorState? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<CursorState>(text);
        }
        catch (JsonException e)
        {
            LocalLog.Error("Registro do cursor ilegível.", e);
            return null;
        }
    }
}
