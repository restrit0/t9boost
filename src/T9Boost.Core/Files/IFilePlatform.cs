namespace T9Boost.Core.Files;

/// <summary>Identidade física de um arquivo. Dois caminhos com a mesma identidade são hard links do mesmo conteúdo.</summary>
public readonly record struct FileIdentity(ulong Volume, UInt128 FileId, int LinkCount);

/// <summary>Operações de sistema de arquivos que dependem do Windows. A implementação portátil atende aos testes.</summary>
public interface IFilePlatform
{
    /// <summary>Caminho físico final, após resolver links e nomes curtos 8.3. Nulo quando não for possível determinar.</summary>
    string? ResolveFinalPath(string path);

    FileIdentity? GetIdentity(string path);

    bool AreOnSameVolume(string path, string otherPath);

    /// <summary>Espaço livre disponível ao usuário no volume que contém o caminho.</summary>
    long GetAvailableSpace(string path);

    /// <summary>Copia fluxos alternativos (como o Zone.Identifier, que marca arquivos baixados da internet).</summary>
    void CopyAlternateStreams(string source, string destination);

    /// <summary>Cria uma pasta acessível somente ao usuário atual, administradores e sistema.</summary>
    void CreatePrivateDirectory(string path);

    /// <summary>Reduz a prioridade de CPU e disco da thread atual até o descarte do objeto retornado.</summary>
    IDisposable BeginBackgroundWork();
}

public class PortableFilePlatform : IFilePlatform
{
    public virtual string? ResolveFinalPath(string path) => Path.GetFullPath(path);

    public virtual FileIdentity? GetIdentity(string path) => null;

    public virtual bool AreOnSameVolume(string path, string otherPath) =>
        string.Equals(FindMount(path), FindMount(otherPath), StringComparison.Ordinal);

    public virtual long GetAvailableSpace(string path) => new DriveInfo(FindMount(path)).AvailableFreeSpace;

    public virtual void CopyAlternateStreams(string source, string destination)
    {
    }

    public virtual void CreatePrivateDirectory(string path) => Directory.CreateDirectory(path);

    public virtual IDisposable BeginBackgroundWork() => NoOp.Instance;

    private static string FindMount(string path)
    {
        var full = Path.GetFullPath(path);
        return DriveInfo.GetDrives().Select(d => d.Name)
            .Where(m => PathGuard.IsInside(full, m))
            .MaxBy(m => m.Length) ?? Path.GetPathRoot(full)!;
    }

    protected sealed class NoOp : IDisposable
    {
        public static readonly NoOp Instance = new();

        public void Dispose()
        {
        }
    }
}
