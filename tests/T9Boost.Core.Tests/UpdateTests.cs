using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Updates;

namespace T9Boost.Core.Tests;

/// <summary>Autoridade certificadora e log de transparência fictícios, para simular releases legítimos e ataques.</summary>
internal sealed class FakeSigstore
{
    private readonly ECDsa _rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
    private readonly ECDsa _logKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly X509Certificate2 _root;
    private readonly string _logId;

    public FakeSigstore()
    {
        var request = new CertificateRequest("O=teste, CN=raiz", _rootKey, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 1, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        _root = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(5));
        _logId = Convert.ToBase64String(SHA256.HashData(_logKey.ExportSubjectPublicKeyInfo()));
    }

    public TrustedRoot Trust => new()
    {
        CertificateAuthorities = [[X509CertificateLoader.LoadCertificate(_root.RawData)]],
        TimestampAuthorities = [],
        TransparencyLogs = new Dictionary<string, byte[]> { [_logId] = _logKey.ExportSubjectPublicKeyInfo() },
    };

    public byte[] Sign(SignerIdentity identity, Dictionary<string, byte[]> files, DateTimeOffset? integrated = null, string runner = "github-hosted", string issuer = SignerIdentity.Issuer, bool breakLog = false)
    {
        var now = DateTimeOffset.UtcNow;
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(new X500DistinguishedName(""), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddUri(new Uri(identity.WorkflowUri));
        request.CertificateExtensions.Add(names.Build(true));
        foreach (var (oid, value) in new[] { ("8", issuer), ("11", runner), ("15", identity.RepositoryId), ("17", identity.OwnerId) })
        {
            var writer = new AsnWriter(AsnEncodingRules.DER);
            writer.WriteCharacterString(UniversalTagNumber.UTF8String, value);
            request.CertificateExtensions.Add(new X509Extension("1.3.6.1.4.1.57264.1." + oid, writer.Encode(), false));
        }

        using var certificate = request.Create(_root.SubjectName, X509SignatureGenerator.CreateForECDsa(_rootKey), now.AddMinutes(-1), now.AddMinutes(9), RandomNumberGenerator.GetBytes(16));
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            _type = "https://in-toto.io/Statement/v1",
            subject = files.Select(f => new { name = f.Key, digest = new { sha256 = Convert.ToHexStringLower(SHA256.HashData(f.Value)) } }),
            predicateType = "https://slsa.dev/provenance/v1",
        });
        var signature = key.SignData(AttestationVerifier.PreAuthenticationEncoding(payload), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var body = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            apiVersion = "0.0.1", kind = "dsse",
            spec = new
            {
                payloadHash = new { algorithm = "sha256", value = Convert.ToHexStringLower(SHA256.HashData(payload)) },
                signatures = new[] { new { signature = Convert.ToBase64String(signature), verifier = Convert.ToBase64String(Encoding.UTF8.GetBytes(certificate.ExportCertificatePem())) } },
            },
        }));
        var time = (integrated ?? now).ToUnixTimeSeconds();
        var signed = $$"""{"body":"{{body}}","integratedTime":{{time}},"logID":"{{Convert.ToHexStringLower(Convert.FromBase64String(_logId))}}","logIndex":42}""";
        var promise = _logKey.SignData(Encoding.UTF8.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            mediaType = "application/vnd.dev.sigstore.bundle.v0.3+json",
            verificationMaterial = new
            {
                certificate = new { rawBytes = Convert.ToBase64String(certificate.RawData) },
                tlogEntries = new[]
                {
                    new
                    {
                        logIndex = "42", logId = new { keyId = _logId }, integratedTime = (breakLog ? time - 1 : time).ToString(),
                        inclusionPromise = new { signedEntryTimestamp = Convert.ToBase64String(promise) }, canonicalizedBody = body,
                    },
                },
            },
            dsseEnvelope = new { payload = Convert.ToBase64String(payload), payloadType = "application/vnd.in-toto+json", signatures = new[] { new { sig = Convert.ToBase64String(signature) } } },
        });
    }
}

public class UpdateTests
{
    private static readonly SemVersion Next = SemVersion.Parse("1.2.0");
    private static readonly byte[] Installer = RandomNumberGenerator.GetBytes(300_000);

    private static byte[] Manifest(string version = "1.2.0", byte[]? installer = null) => JsonSerializer.SerializeToUtf8Bytes(
        new UpdateManifest(1, version, DateTime.UtcNow, 0, UpdateService.InstallerName, (installer ?? Installer).Length, Convert.ToHexStringLower(SHA256.HashData(installer ?? Installer))),
        ManifestJson.Default.UpdateManifest);

    private static Dictionary<string, byte[]> Files(byte[] manifest, byte[]? installer = null) =>
        new() { [UpdateService.ManifestName] = manifest, [UpdateService.InstallerName] = installer ?? Installer };

    [Fact]
    public void Notas_de_versao_viram_titulos_itens_e_destaques()
    {
        var notes = ReleaseNotes.Parse("**Painel**\r\n\r\n- **FPS**: clique em **autorizar**.\n- Abra com `Ctrl+F10` ou veja [a página](https://exemplo).\n\n## Outros\nTexto com 2 * 3 e ** solto.");
        Assert.Equal([NoteKind.Heading, NoteKind.Item, NoteKind.Item, NoteKind.Heading, NoteKind.Paragraph], notes.Select(n => n.Kind));
        Assert.Equal([new("FPS", NoteStyle.Strong), new(": clique em ", NoteStyle.Normal), new("autorizar", NoteStyle.Strong), new(".", NoteStyle.Normal)], notes[1].Spans);
        Assert.Equal([new("Abra com ", NoteStyle.Normal), new("Ctrl+F10", NoteStyle.Code), new(" ou veja a página.", NoteStyle.Normal)], notes[2].Spans);
        Assert.Equal([new("Texto com 2 * 3 e ** solto.", NoteStyle.Normal)], notes[4].Spans);
        Assert.Empty(ReleaseNotes.Parse(null));
    }

    [Fact]
    public void GenuineReleaseIsAccepted()
    {
        var sigstore = new FakeSigstore();
        var manifest = Manifest();
        var bundle = sigstore.Sign(UpdateService.IdentityFor(Next), Files(manifest));
        var verified = UpdateService.VerifyManifest(manifest, bundle, Next, new(sigstore.Trust), UpdateService.IdentityFor(Next));
        Assert.Equal("1.2.0", verified.Version);
    }

    [Fact]
    public void EveryForgeryIsRejected()
    {
        var sigstore = new FakeSigstore();
        var identity = UpdateService.IdentityFor(Next);
        var manifest = Manifest();
        void Rejected(byte[] bundle, byte[]? otherManifest = null, SemVersion? version = null, TrustedRoot? trust = null) =>
            Assert.Throws<UpdateException>(() => UpdateService.VerifyManifest(otherManifest ?? manifest, bundle, version ?? Next, new(trust ?? sigstore.Trust), UpdateService.IdentityFor(version ?? Next)));

        var good = sigstore.Sign(identity, Files(manifest));
        Rejected(good, Manifest(installer: [1, 2, 3])); // Manifesto trocado
        Rejected(good, version: SemVersion.Parse("1.3.0")); // Versão antiga apresentada como nova
        Rejected(good, trust: new FakeSigstore().Trust); // Outra autoridade
        Rejected(new FakeSigstore().Sign(identity, Files(manifest)));
        Rejected(sigstore.Sign(identity with { WorkflowUri = "https://github.com/outro/t9boost/.github/workflows/release.yml@refs/tags/v1.2.0" }, Files(manifest)));
        Rejected(sigstore.Sign(identity with { WorkflowUri = identity.WorkflowUri.Replace("refs/tags/v1.2.0", "refs/heads/main") }, Files(manifest)));
        Rejected(sigstore.Sign(identity with { WorkflowUri = identity.WorkflowUri.Replace("release.yml", "ci.yml") }, Files(manifest)));
        Rejected(sigstore.Sign(identity with { RepositoryId = "1" }, Files(manifest))); // Nome da conta reaproveitado por terceiros
        Rejected(sigstore.Sign(identity with { OwnerId = "1" }, Files(manifest)));
        Rejected(sigstore.Sign(identity, Files(manifest), runner: "self-hosted"));
        Rejected(sigstore.Sign(identity, Files(manifest), issuer: "https://exemplo.invalid"));
        Rejected(sigstore.Sign(identity, Files(manifest), integrated: DateTimeOffset.UtcNow.AddHours(1))); // Assinado depois de o certificado expirar
        Rejected(sigstore.Sign(identity, Files(manifest), breakLog: true)); // Horário adulterado
        Rejected(sigstore.Sign(identity, new() { [UpdateService.ManifestName] = manifest })); // Instalador fora da atestação
        Rejected(sigstore.Sign(identity, Files(manifest, installer: [9])));
        Rejected("{}"u8.ToArray());
        Rejected("não é json"u8.ToArray());
    }

    [Fact]
    public void TamperedSignatureOrPayloadIsRejected()
    {
        var sigstore = new FakeSigstore();
        var manifest = Manifest();
        var text = Encoding.UTF8.GetString(sigstore.Sign(UpdateService.IdentityFor(Next), Files(manifest)));
        using var json = JsonDocument.Parse(text);
        var payload = json.RootElement.GetProperty("dsseEnvelope").GetProperty("payload").GetString()!;
        var evil = Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String(payload)).Replace("Statement/v1", "Statement/v2")));
        Assert.Throws<AttestationException>(() => new AttestationVerifier(sigstore.Trust).Verify(Encoding.UTF8.GetBytes(text.Replace(payload, evil)), UpdateService.IdentityFor(Next)));
    }

    [Fact]
    public void EmbeddedTrustRootLoads()
    {
        var root = TrustedRoot.LoadEmbedded();
        Assert.NotEmpty(root.CertificateAuthorities);
        Assert.NotEmpty(root.TimestampAuthorities);
        Assert.NotEmpty(root.TransparencyLogs);
    }

    private sealed class FakeGitHub(Dictionary<string, byte[]> responses) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public Func<Uri, HttpResponseMessage?>? Intercept { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            if (Intercept?.Invoke(request.RequestUri) is { } custom) return Task.FromResult(custom);
            return Task.FromResult(responses.TryGetValue(request.RequestUri.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static byte[] Releases(params string[] versions) => JsonSerializer.SerializeToUtf8Bytes(versions.Select(v => new
    {
        tag_name = "v" + v, name = "T9Boost " + v, body = "- Novidade", draft = false, prerelease = v.Contains('-'), published_at = DateTime.UtcNow, html_url = "https://github.com/restrit0/t9boost/releases/tag/v" + v,
        assets = new[] { UpdateService.InstallerName, UpdateService.ManifestName, UpdateService.AttestationName }
            .Select(n => new { name = n, browser_download_url = $"https://github.com/restrit0/t9boost/releases/download/v{v}/{n}" }),
    }));

    private static (UpdateService Service, FakeGitHub GitHub) Create(Sandbox box, string current, byte[]? servedInstaller = null)
    {
        var sigstore = new FakeSigstore();
        var manifest = Manifest();
        const string path = "/restrit0/t9boost/releases/download/v1.2.0/";
        var github = new FakeGitHub(new()
        {
            ["/repos/restrit0/t9boost/releases"] = Releases("1.1.0", "1.3.0-beta.1", "1.2.0", "1.0.0"),
            [path + UpdateService.ManifestName] = manifest,
            [path + UpdateService.AttestationName] = sigstore.Sign(UpdateService.IdentityFor(Next), Files(manifest)),
            [path + UpdateService.InstallerName] = servedInstaller ?? Installer,
        });
        return (new(new HttpClient(github), new(sigstore.Trust), Path.Combine(box.Root, "updates"), SemVersion.Parse(current)), github);
    }

    [Fact]
    public async Task ChecksChannelsAndCurrentVersion()
    {
        using var box = new Sandbox();
        Assert.Equal("1.2.0", (await Create(box, "1.1.0").Service.CheckAsync(false, default))!.Version.ToString());
        Assert.Equal("1.3.0-beta.1", (await Create(box, "1.1.0").Service.CheckAsync(true, default))!.Version.ToString());
        Assert.Null(await Create(box, "1.2.0").Service.CheckAsync(false, default));
    }

    [Fact]
    public async Task DownloadsVerifiesHoldsAndReusesCache()
    {
        using var box = new Sandbox();
        var (service, github) = Create(box, "1.1.0");
        var release = (await service.CheckAsync(false, default))!;
        using (var installer = await service.DownloadAsync(release, null, default))
        {
            Assert.Equal(Installer, await File.ReadAllBytesAsync(installer.Path));
            if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.WriteAllText(installer.Path, "troca"));
        }

        var before = github.Requests.Count(r => r.EndsWith(".exe"));
        (await service.DownloadAsync(release, null, default)).Dispose();
        Assert.Equal(before, github.Requests.Count(r => r.EndsWith(".exe")));

        var cached = service.OpenCached(Next);
        Assert.NotNull(cached);
        cached.Dispose();
        await File.WriteAllTextAsync(Path.Combine(box.Root, "updates", "T9Boost-Setup-1.2.0.exe"), "adulterado");
        Assert.Null(service.OpenCached(Next));
    }

    [Theory]
    [InlineData(300_000)]
    [InlineData(100)]
    [InlineData(400_000)]
    public async Task WrongInstallerIsDiscarded(int size)
    {
        using var box = new Sandbox();
        var (service, _) = Create(box, "1.1.0", new byte[size]);
        var release = (await service.CheckAsync(false, default))!;
        await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(release, null, default));
        Assert.Empty(Directory.GetFiles(Path.Combine(box.Root, "updates"), "*.exe*"));
    }

    [Fact]
    public async Task NetworkFailuresAndForeignRedirectsAreReported()
    {
        using var box = new Sandbox();
        var (service, github) = Create(box, "1.1.0");
        github.Intercept = _ => throw new HttpRequestException("sem internet");
        await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(false, default));
        github.Intercept = _ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://exemplo.invalid/x") } };
        await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(false, default));
        github.Intercept = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(false, default));
        github.Intercept = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") };
        await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync(false, default));
    }

    [Fact]
    public void RollbackIsOfferedAfterTwoFailedStarts()
    {
        using var box = new Sandbox();
        var marker = new UpdateMarker(Path.Combine(box.Root, "updates"));
        marker.Write(new("1.1.0", "1.2.0"));
        Assert.Null(marker.RegisterStart(SemVersion.Parse("1.1.0"))); // A instalação não chegou a acontecer.
        Assert.Null(marker.RegisterStart(Next));
        Assert.Null(marker.RegisterStart(Next));
        Assert.Equal("1.1.0", marker.RegisterStart(Next)!.From);

        marker.Write(new("1.1.0", "1.2.0"));
        Assert.Null(marker.RegisterStart(Next));
        Assert.NotNull(marker.ConfirmHealthy(Next));
        Assert.Null(marker.ConfirmHealthy(Next));
        Assert.Null(marker.RegisterStart(Next));
    }
}
