using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using T9Boost.Core.Common;
using T9Boost.Core.Files;

namespace T9Boost.Core.Updates;

/// <summary>Manifesto publicado com cada versão. É um dos arquivos cobertos pela atestação, portanto não pode ser adulterado.</summary>
public sealed record UpdateManifest(int Schema, string Version, DateTime PublishedUtc, int MinimumWindowsBuild, string InstallerName, long InstallerSize, string InstallerSha256);

[JsonSerializable(typeof(UpdateManifest))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
public sealed partial class ManifestJson : JsonSerializerContext;

public sealed record ReleaseInfo(SemVersion Version, string Title, string Notes, DateTime PublishedUtc, Uri Page, Uri Installer, Uri Manifest, Uri Attestation);

/// <summary>Instalador já verificado. O arquivo permanece aberto, impedindo que seja trocado entre a verificação e a execução.</summary>
public sealed class VerifiedInstaller(string path, SemVersion version, FileStream hold) : IDisposable
{
    public string Path { get; } = path;
    public SemVersion Version { get; } = version;
    public void Dispose() => hold.Dispose();
}

public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Consulta, baixa e valida versões publicadas no GitHub Releases. Não usa nem armazena nenhum token.</summary>
public sealed class UpdateService(HttpClient http, AttestationVerifier verifier, string cacheDirectory, SemVersion current)
{
    public const string Repository = "restrit0/t9boost";
    public const string InstallerName = "T9Boost-Setup.exe";
    public const string ManifestName = "t9boost-update.json";
    public const string AttestationName = "t9boost-attestation.json";
    private const string RepositoryId = "1508719385";
    private const string OwnerId = "218138446";
    private const long MaximumInstallerSize = 600L * 1024 * 1024;
    private const int MaximumMetadataSize = 4 * 1024 * 1024;

    private static readonly string[] AllowedHosts = ["api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    public static SignerIdentity IdentityFor(SemVersion version) =>
        new($"https://github.com/{Repository}/.github/workflows/release.yml@refs/tags/v{version}", RepositoryId, OwnerId);

    public static HttpClient CreateHttpClient(SemVersion version)
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("T9Boost", version.ToString()));
        return client;
    }

    /// <summary>A versão mais nova que a instalada, ou nulo quando já está atualizado.</summary>
    public async Task<ReleaseInfo?> CheckAsync(bool includePreReleases, CancellationToken cancellation) =>
        (await ListAsync(cancellation).ConfigureAwait(false)).FirstOrDefault(r => r.Version > current && (includePreReleases || !r.Version.IsPreRelease));

    /// <summary>Todas as versões publicadas e completas, da mais nova para a mais antiga.</summary>
    public async Task<IReadOnlyList<ReleaseInfo>> ListAsync(CancellationToken cancellation)
    {
        var bytes = await DownloadSmallAsync(new Uri($"https://api.github.com/repos/{Repository}/releases?per_page=30"), cancellation).ConfigureAwait(false);
        try
        {
            return ParseReleases(bytes);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UpdateException("O GitHub respondeu em um formato inesperado.", e);
        }
    }

    internal static IReadOnlyList<ReleaseInfo> ParseReleases(ReadOnlyMemory<byte> bytes)
    {
        using var json = JsonDocument.Parse(bytes);
        var releases = new List<ReleaseInfo>();
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || !SemVersion.TryParse(release.GetProperty("tag_name").GetString(), out var version)) continue;
            var assets = release.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!, a => new Uri(a.GetProperty("browser_download_url").GetString()!));
            if (!assets.TryGetValue(InstallerName, out var installer) || !assets.TryGetValue(ManifestName, out var manifest) || !assets.TryGetValue(AttestationName, out var attestation)) continue;
            releases.Add(new(version, release.GetProperty("name").GetString() ?? $"T9Boost {version}", release.GetProperty("body").GetString() ?? "",
                release.GetProperty("published_at").GetDateTime().ToUniversalTime(), new Uri(release.GetProperty("html_url").GetString()!), installer, manifest, attestation));
        }

        return [.. releases.OrderByDescending(r => r.Version)];
    }

    /// <summary>Baixa e valida. O manifesto e sua assinatura são verificados antes de o instalador começar a ser baixado.</summary>
    public async Task<VerifiedInstaller> DownloadAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken cancellation)
    {
        var manifestBytes = await DownloadSmallAsync(release.Manifest, cancellation).ConfigureAwait(false);
        var attestation = await DownloadSmallAsync(release.Attestation, cancellation).ConfigureAwait(false);
        var manifest = VerifyManifest(manifestBytes, attestation, release.Version, verifier, IdentityFor(release.Version));
        if (OperatingSystem.IsWindows() && Environment.OSVersion.Version.Build < manifest.MinimumWindowsBuild)
            throw new UpdateException($"Esta versão exige o Windows na compilação {manifest.MinimumWindowsBuild} ou mais recente.");

        Directory.CreateDirectory(cacheDirectory);
        var target = Path.Combine(cacheDirectory, $"T9Boost-Setup-{release.Version}.exe");
        if (TryOpenVerified(target, manifest.InstallerSha256, cancellation) is { } cached)
        {
            await File.WriteAllBytesAsync(target + ".manifest", manifestBytes, cancellation).ConfigureAwait(false);
            await File.WriteAllBytesAsync(target + ".attestation", attestation, cancellation).ConfigureAwait(false);
            progress?.Report(1);
            return new(target, release.Version, cached);
        }

        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!).AvailableFreeSpace < manifest.InstallerSize * 3)
            throw new UpdateException("Não há espaço suficiente em disco para baixar e instalar a atualização.");

        var partial = target + ".parcial";
        try
        {
            using (var response = await GetAsync(release.Installer, cancellation).ConfigureAwait(false))
            await using (var input = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false))
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                int read;
                while ((read = await ReadWithTimeoutAsync(input, buffer, cancellation).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > manifest.InstallerSize) throw new UpdateException("O arquivo baixado é maior que o anunciado.");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
                    progress?.Report((double)total / manifest.InstallerSize);
                }

                output.Flush(flushToDisk: true);
            }

            File.Move(partial, target, overwrite: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException)
        {
            throw new UpdateException("O download foi interrompido. Nada foi alterado; tente novamente.", e);
        }
        finally
        {
            File.Delete(partial);
        }

        if (TryOpenVerified(target, manifest.InstallerSha256, cancellation) is { } hold)
        {
            // Guardados para que esta versão possa ser reinstalada e novamente comprovada mesmo sem internet.
            await File.WriteAllBytesAsync(target + ".manifest", manifestBytes, cancellation).ConfigureAwait(false);
            await File.WriteAllBytesAsync(target + ".attestation", attestation, cancellation).ConfigureAwait(false);
            return new(target, release.Version, hold);
        }

        File.Delete(target);
        throw new UpdateException("O instalador baixado não confere com o manifesto assinado e foi descartado.");
    }

    /// <summary>Abre um instalador já baixado, refazendo toda a verificação. Usado para voltar à versão anterior sem internet.</summary>
    public VerifiedInstaller? OpenCached(SemVersion version, CancellationToken cancellation = default)
    {
        var target = Path.Combine(cacheDirectory, $"T9Boost-Setup-{version}.exe");
        try
        {
            if (!File.Exists(target) || !File.Exists(target + ".manifest") || !File.Exists(target + ".attestation")) return null;
            var manifest = VerifyManifest(File.ReadAllBytes(target + ".manifest"), File.ReadAllBytes(target + ".attestation"), version, verifier, IdentityFor(version));
            return TryOpenVerified(target, manifest.InstallerSha256, cancellation) is { } hold ? new(target, version, hold) : null;
        }
        catch (Exception e) when (e is UpdateException or IOException or UnauthorizedAccessException or JsonException)
        {
            LocalLog.Error($"Instalador em cache da versão {version} recusado.", e);
            return null;
        }
    }

    public static UpdateManifest VerifyManifest(byte[] manifestBytes, byte[] attestation, SemVersion version, AttestationVerifier verifier, SignerIdentity identity)
    {
        IReadOnlyDictionary<string, string> subjects;
        try
        {
            subjects = verifier.Verify(attestation, identity);
        }
        catch (AttestationException e)
        {
            throw new UpdateException($"A autenticidade da versão {version} não pôde ser comprovada: {e.Message}", e);
        }

        if (!subjects.TryGetValue(ManifestName, out var manifestHash) || manifestHash != Convert.ToHexStringLower(SHA256.HashData(manifestBytes)))
            throw new UpdateException("O manifesto da atualização foi alterado após a publicação.");
        var manifest = JsonSerializer.Deserialize(manifestBytes, ManifestJson.Default.UpdateManifest);
        if (manifest is not { Schema: 1, InstallerName: InstallerName } || manifest.Version != version.ToString() || manifest.InstallerSize is <= 0 or > MaximumInstallerSize)
            throw new UpdateException("O manifesto da atualização é incompatível com esta versão do T9Boost.");
        if (!subjects.TryGetValue(InstallerName, out var installerHash) || installerHash != manifest.InstallerSha256)
            throw new UpdateException("O instalador não está coberto pela atestação.");
        return manifest;
    }

    /// <summary>Remove instaladores antigos do cache, mantendo os das versões indicadas (atual e anterior).</summary>
    public void TrimCache(params SemVersion[] keep)
    {
        if (!Directory.Exists(cacheDirectory)) return;
        var names = keep.Select(v => $"T9Boost-Setup-{v}.exe").SelectMany(n => new[] { n, n + ".manifest", n + ".attestation" }).ToHashSet(PathGuard.Comparer);
        foreach (var file in Directory.GetFiles(cacheDirectory, "T9Boost-Setup-*"))
        {
            if (names.Contains(Path.GetFileName(file))) continue;
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LocalLog.Warn("Instalador antigo ainda em uso.");
            }
        }
    }

    private static FileStream? TryOpenVerified(string path, string sha256, CancellationToken cancellation)
    {
        if (!File.Exists(path)) return null;
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexStringLower(SafeFileMover.Hash(stream, cancellation)) == sha256) return stream;
        stream.Dispose();
        return null;
    }

    private async Task<byte[]> DownloadSmallAsync(Uri uri, CancellationToken cancellation)
    {
        try
        {
            using var response = await GetAsync(uri, cancellation).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await ReadWithTimeoutAsync(stream, chunk, cancellation).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaximumMetadataSize) throw new UpdateException("Resposta maior que o esperado.");
            }

            return buffer.ToArray();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException)
        {
            throw new UpdateException("Não foi possível acessar o GitHub. Verifique a conexão; o T9Boost continua funcionando normalmente sem internet.", e);
        }
    }

    /// <summary>Segue redirecionamentos manualmente, aceitando apenas HTTPS e domínios do GitHub.</summary>
    private async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken cancellation)
    {
        for (var hop = 0; hop < 5; hop++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)) throw new UpdateException($"Endereço não permitido: {uri.Host}.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            HttpResponseMessage response;
            try
            {
                response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                throw new TimeoutException("O GitHub demorou para responder.");
            }

            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                response.Dispose();
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                response.Dispose();
                throw new UpdateException("O GitHub limitou temporariamente as consultas deste endereço de internet. Tente novamente mais tarde.");
            }

            response.EnsureSuccessStatusCode();
            return response;
        }

        throw new UpdateException("Redirecionamentos demais.");
    }

    private static async Task<int> ReadWithTimeoutAsync(Stream stream, byte[] buffer, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            return await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("O download parou de responder.");
        }
    }
}
