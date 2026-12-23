using System.Buffers;
using System.Security.Cryptography;
using T9Boost.Core.Common;

namespace T9Boost.Core.Files;

public enum MoveStatus
{
    Success,
    Simulated,
    Missing,
    Changed,
    Locked,
    Protected,
    LinkRefused,
    DestinationExists,
    NotEnoughSpace,
    AccessDenied,
    IntegrityMismatch,
    NotEmpty,
    Cancelled,
    Failed,
}

public sealed record MoveResult(MoveStatus Status, string? Error = null, string? Sha256 = null, bool Copied = false)
{
    public bool Succeeded => Status is MoveStatus.Success;

    public static string Describe(MoveStatus status) => status switch
    {
        MoveStatus.Success => "Concluído",
        MoveStatus.Simulated => "Simulado (nada foi alterado)",
        MoveStatus.Missing => "O arquivo não existe mais",
        MoveStatus.Changed => "O arquivo mudou depois da análise",
        MoveStatus.Locked => "Em uso por outro programa",
        MoveStatus.Protected => "Protegido",
        MoveStatus.LinkRefused => "Link simbólico ou ponto de montagem",
        MoveStatus.DestinationExists => "Já existe um arquivo no destino",
        MoveStatus.NotEnoughSpace => "Espaço insuficiente no destino",
        MoveStatus.AccessDenied => "Sem permissão",
        MoveStatus.IntegrityMismatch => "A cópia não passou na verificação de integridade",
        MoveStatus.NotEmpty => "A pasta não está mais vazia",
        MoveStatus.Cancelled => "Cancelado",
        _ => "Falha",
    };
}

/// <summary>
/// Move arquivos sem risco de perda. No mesmo volume a troca é atômica. Entre volumes, copia, grava em disco, relê a cópia,
/// compara SHA-256 e só então remove o original, mantendo-o aberto contra alterações durante todo o processo.
/// Nunca sobrescreve e nunca segue links.
/// </summary>
public sealed class SafeFileMover(IFilePlatform platform)
{
    public const string PartialSuffix = ".t9parcial";

    /// <summary>Folga mantida livre no destino, para nunca deixar um disco completamente cheio.</summary>
    public long ReservedSpace { get; init; } = 512L * 1024 * 1024;

    private const int BufferSize = 1024 * 1024;

    /// <summary>Verificações feitas imediatamente antes de mover. Também são o corpo do modo de simulação.</summary>
    public MoveResult Validate(FileExpectation expected, string destination)
    {
        try
        {
            if (!PathGuard.TryNormalize(expected.Path, out var source) || !PathGuard.TryNormalize(destination, out var target))
                return new(MoveStatus.Failed, "Caminho inválido.");
            if (ValidateSource(expected, source) is { } refused) return refused;
            if (File.Exists(target) || Directory.Exists(target)) return new(MoveStatus.DestinationExists);
            var parent = ExistingParent(target);
            if (PathGuard.ContainsReparsePoint(parent, Path.GetPathRoot(parent)!)) return new(MoveStatus.LinkRefused, "O destino está dentro de um link.");
            if (!platform.AreOnSameVolume(source, parent) && platform.GetAvailableSpace(parent) < expected.Size + ReservedSpace) return new(MoveStatus.NotEnoughSpace);
            return new(MoveStatus.Simulated);
        }
        catch (Exception e)
        {
            return FromException(e);
        }
    }

    public MoveResult Move(FileExpectation expected, string destination, IProgress<long>? copied = null, CancellationToken cancellation = default)
    {
        var validation = Validate(expected, destination);
        if (validation.Status != MoveStatus.Simulated) return validation;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return platform.AreOnSameVolume(expected.Path, ExistingParent(destination))
                ? Rename(expected, destination, copied)
                : CopyVerifyDelete(expected, destination, copied, cancellation);
        }
        catch (Exception e)
        {
            return FromException(e);
        }
    }

    /// <summary>
    /// Exclusão definitiva, com as mesmas verificações de um movimento. O arquivo é aberto com exclusividade e conferido por essa abertura,
    /// de modo que nada possa trocá-lo ou alterá-lo entre a conferência e a exclusão.
    /// </summary>
    public MoveResult Delete(FileExpectation expected, bool simulate)
    {
        try
        {
            if (!PathGuard.TryNormalize(expected.Path, out var source)) return new(MoveStatus.Failed, "Caminho inválido.");
            if (ValidateSource(expected, source) is { } refused) return refused;
            using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None, 1))
            {
            }

            using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Delete, 1);
            var info = new FileInfo(source);
            if (stream.Length != expected.Size || !SameTime(info.LastWriteTimeUtc, expected.ModifiedUtc)) return new(MoveStatus.Changed);
            if (simulate) return new(MoveStatus.Simulated);

            var attributes = info.Attributes;
            var readOnly = (attributes & FileAttributes.ReadOnly) != 0;
            if (readOnly) File.SetAttributes(source, attributes & ~FileAttributes.ReadOnly);
            try
            {
                File.Delete(source);
            }
            catch
            {
                if (readOnly) File.SetAttributes(source, attributes);
                throw;
            }

            return new(MoveStatus.Success, Copied: true);
        }
        catch (Exception e)
        {
            return FromException(e);
        }
    }

    private MoveResult? ValidateSource(FileExpectation expected, string source)
    {
        var info = new FileInfo(source);
        if (!info.Exists) return new(MoveStatus.Missing);
        if (PathGuard.ContainsReparsePoint(source, Path.GetPathRoot(source)!)) return new(MoveStatus.LinkRefused);
        if (platform.ResolveFinalPath(source) is { } final && !final.Equals(source, PathGuard.Comparison))
            return new(MoveStatus.LinkRefused, "O caminho real do arquivo é diferente do informado.");
        return info.Length != expected.Size || !SameTime(info.LastWriteTimeUtc, expected.ModifiedUtc) ? new(MoveStatus.Changed) : null;
    }

    private static MoveResult Rename(FileExpectation expected, string destination, IProgress<long>? copied)
    {
        // Abrir com exclusividade confirma que nenhum programa está usando o arquivo.
        using (new FileStream(expected.Path, FileMode.Open, FileAccess.Read, FileShare.None, 1))
        {
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(expected.Path, destination, overwrite: false);
        copied?.Report(expected.Size);
        return new(MoveStatus.Success);
    }

    private MoveResult CopyVerifyDelete(FileExpectation expected, string destination, IProgress<long>? copied, CancellationToken cancellation)
    {
        var partial = destination + PartialSuffix;
        var destinationCreated = false;
        try
        {
            // Teste de exclusividade; em seguida o arquivo permanece aberto negando qualquer escrita até o fim.
            using (new FileStream(expected.Path, FileMode.Open, FileAccess.Read, FileShare.None, 1))
            {
            }

            using var source = new FileStream(expected.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan);
            var info = new FileInfo(expected.Path);
            if (source.Length != expected.Size || !SameTime(info.LastWriteTimeUtc, expected.ModifiedUtc)) return new(MoveStatus.Changed);
            var (created, modified, accessed, attributes) = (info.CreationTimeUtc, info.LastWriteTimeUtc, info.LastAccessTimeUtc, info.Attributes);

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            byte[] sourceHash;
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
            {
                output.SetLength(source.Length);
                sourceHash = CopyAndHash(source, output, copied, cancellation);
                output.Flush(flushToDisk: true);
            }

            platform.CopyAlternateStreams(expected.Path, partial);

            byte[] copyHash;
            using (var check = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
            {
                if (check.Length != expected.Size) return Discard(partial, MoveStatus.IntegrityMismatch);
                copyHash = Hash(check, cancellation);
            }

            if (!CryptographicOperations.FixedTimeEquals(sourceHash, copyHash)) return Discard(partial, MoveStatus.IntegrityMismatch);

            File.SetCreationTimeUtc(partial, created);
            File.SetLastWriteTimeUtc(partial, modified);
            File.SetLastAccessTimeUtc(partial, accessed);
            var kept = attributes & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive | FileAttributes.NotContentIndexed);
            File.SetAttributes(partial, kept == 0 ? FileAttributes.Normal : kept);
            cancellation.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: false);
            destinationCreated = true;

            // Ponto de não retorno: a cópia está íntegra no destino. Só agora o original pode sair.
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(expected.Path, attributes & ~FileAttributes.ReadOnly);
            try
            {
                File.Delete(expected.Path);
            }
            catch
            {
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(expected.Path, attributes);
                throw;
            }

            return new(MoveStatus.Success, Sha256: Convert.ToHexStringLower(sourceHash), Copied: true);
        }
        catch (Exception e)
        {
            DeleteCopy(partial);
            // O original não saiu do lugar, então a cópia concluída é redundante e deve ser desfeita.
            if (destinationCreated && File.Exists(expected.Path)) DeleteCopy(destination);
            return FromException(e);
        }
    }

    public static byte[] Hash(Stream stream, CancellationToken cancellation) => CopyAndHash(stream, null, null, cancellation);

    private static byte[] CopyAndHash(Stream source, Stream? output, IProgress<long>? progress, CancellationToken cancellation)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            int read;
            while ((read = source.Read(buffer, 0, BufferSize)) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
                output?.Write(buffer, 0, read);
                progress?.Report(read);
            }

            return hash.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static MoveResult Discard(string partial, MoveStatus status)
    {
        DeleteCopy(partial);
        return new(status);
    }

    private static void DeleteCopy(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Warn($"Cópia incompleta não pôde ser removida: {path}");
        }
    }

    internal static string ExistingParent(string path)
    {
        var parent = Path.GetDirectoryName(path)!;
        while (!Directory.Exists(parent)) parent = Path.GetDirectoryName(parent) ?? throw new DirectoryNotFoundException($"Unidade inexistente: {path}");
        return parent;
    }

    // FAT e exFAT guardam horários com precisão de até 2 segundos.
    internal static bool SameTime(DateTime a, DateTime b) => (a - b).Duration() <= TimeSpan.FromSeconds(2);

    internal static MoveResult FromException(Exception e) => e switch
    {
        OperationCanceledException => new(MoveStatus.Cancelled),
        FileNotFoundException or DirectoryNotFoundException => new(MoveStatus.Missing, e.Message),
        UnauthorizedAccessException => new(MoveStatus.AccessDenied, e.Message),
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 || (!OperatingSystem.IsWindows() && io.HResult is 11) => new(MoveStatus.Locked, e.Message),
        IOException io when (io.HResult & 0xFFFF) is 39 or 112 || (!OperatingSystem.IsWindows() && io.HResult is 28) => new(MoveStatus.NotEnoughSpace, e.Message),
        _ => new(MoveStatus.Failed, e.Message),
    };
}
