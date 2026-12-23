using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace T9Boost.Core.Updates;

public sealed class AttestationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Quem pode assinar uma atualização: exatamente o workflow de release deste repositório, na tag da versão.</summary>
public sealed record SignerIdentity(string WorkflowUri, string RepositoryId, string OwnerId)
{
    public const string Issuer = "https://token.actions.githubusercontent.com";
}

/// <summary>Chaves públicas e autoridades do Sigstore, fixadas dentro do executável.</summary>
public sealed class TrustedRoot
{
    public required IReadOnlyList<IReadOnlyList<X509Certificate2>> CertificateAuthorities { get; init; }
    public required IReadOnlyList<IReadOnlyList<X509Certificate2>> TimestampAuthorities { get; init; }

    /// <summary>Chaves ECDSA do log de transparência, por identificador (Base64).</summary>
    public required IReadOnlyDictionary<string, byte[]> TransparencyLogs { get; init; }

    public static TrustedRoot LoadEmbedded()
    {
        using var stream = typeof(TrustedRoot).Assembly.GetManifestResourceStream("sigstore-trusted-root.json") ?? throw new InvalidOperationException("Raiz de confiança ausente.");
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        return new TrustedRoot
        {
            CertificateAuthorities = Chains(root.GetProperty("certificateAuthorities")),
            TimestampAuthorities = Chains(root.GetProperty("timestampAuthorities")),
            TransparencyLogs = root.GetProperty("tlogs").EnumerateArray()
                .Where(t => t.GetProperty("publicKey").GetProperty("keyDetails").GetString() == "PKIX_ECDSA_P256_SHA_256")
                .ToDictionary(t => t.GetProperty("logId").GetProperty("keyId").GetString()!, t => t.GetProperty("publicKey").GetProperty("rawBytes").GetBytesFromBase64()),
        };

        static List<IReadOnlyList<X509Certificate2>> Chains(JsonElement element) =>
            [.. element.EnumerateArray().Select(a => (IReadOnlyList<X509Certificate2>)[.. a.GetProperty("certChain").GetProperty("certificates").EnumerateArray()
                .Select(c => X509CertificateLoader.LoadCertificate(c.GetProperty("rawBytes").GetBytesFromBase64()))])];
    }
}

/// <summary>
/// Verifica atestações de procedência do GitHub (Sigstore, formato de bundle 0.3). Não existe chave privada do T9Boost para vazar:
/// cada release é assinado por um certificado de curta duração, emitido somente para o workflow autorizado.
/// Etapas: horário confiável → cadeia do certificado até a raiz fixada → identidade do workflow → assinatura → hash dos arquivos.
/// </summary>
public sealed class AttestationVerifier(TrustedRoot trust)
{
    private const string PayloadType = "application/vnd.in-toto+json";

    /// <returns>SHA-256 (hexadecimal minúsculo) de cada arquivo coberto pela atestação.</returns>
    public IReadOnlyDictionary<string, string> Verify(ReadOnlyMemory<byte> bundle, SignerIdentity expected)
    {
        try
        {
            using var json = JsonDocument.Parse(bundle);
            var root = json.RootElement;
            var material = root.GetProperty("verificationMaterial");
            var envelope = root.GetProperty("dsseEnvelope");
            if (envelope.GetProperty("payloadType").GetString() != PayloadType) throw new AttestationException("Tipo de atestação inesperado.");
            var payload = envelope.GetProperty("payload").GetBytesFromBase64();
            var signatures = envelope.GetProperty("signatures");
            if (signatures.GetArrayLength() != 1) throw new AttestationException("A atestação deve ter exatamente uma assinatura.");
            var signature = signatures[0].GetProperty("sig").GetBytesFromBase64();

            using var leaf = X509CertificateLoader.LoadCertificate(CertificateBytes(material));
            var signedAt = TrustedTime(material, leaf, payload, signature);
            VerifyChain(leaf, signedAt);
            VerifyIdentity(leaf, expected);

            using var key = leaf.GetECDsaPublicKey() ?? throw new AttestationException("Tipo de chave inesperado no certificado.");
            if (!key.VerifyData(PreAuthenticationEncoding(payload), signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                throw new AttestationException("A assinatura da atestação não confere.");

            return Subjects(payload);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or CryptographicException or AsnContentException or IndexOutOfRangeException)
        {
            throw new AttestationException("A atestação está malformada.", e);
        }
    }

    private static byte[] CertificateBytes(JsonElement material) =>
        material.TryGetProperty("certificate", out var single)
            ? single.GetProperty("rawBytes").GetBytesFromBase64()
            : material.GetProperty("x509CertificateChain").GetProperty("certificates")[0].GetProperty("rawBytes").GetBytesFromBase64();

    /// <summary>O certificado vale por minutos; por isso o momento da assinatura precisa ser atestado por terceiros.</summary>
    private DateTimeOffset TrustedTime(JsonElement material, X509Certificate2 leaf, byte[] payload, byte[] signature)
    {
        if (material.TryGetProperty("tlogEntries", out var entries))
            foreach (var entry in entries.EnumerateArray())
                if (TransparencyLogTime(entry, leaf, payload, signature) is { } logged) return logged;

        if (material.TryGetProperty("timestampVerificationData", out var data) && data.TryGetProperty("rfc3161Timestamps", out var stamps))
            foreach (var stamp in stamps.EnumerateArray())
                if (TimestampAuthorityTime(stamp.GetProperty("signedTimestamp").GetBytesFromBase64(), signature) is { } stamped) return stamped;

        throw new AttestationException("A atestação não possui um horário confiável.");
    }

    private DateTimeOffset? TransparencyLogTime(JsonElement entry, X509Certificate2 leaf, byte[] payload, byte[] signature)
    {
        if (!entry.TryGetProperty("inclusionPromise", out var promise) || !promise.TryGetProperty("signedEntryTimestamp", out var timestamp)) return null;
        var logId = entry.GetProperty("logId").GetProperty("keyId").GetString()!;
        if (!trust.TransparencyLogs.TryGetValue(logId, out var publicKey)) return null;

        var body = entry.GetProperty("canonicalizedBody").GetString()!;
        var integrated = Integer(entry.GetProperty("integratedTime"));
        var index = Integer(entry.GetProperty("logIndex"));
        // JSON canônico (RFC 8785): chaves em ordem alfabética, sem espaços. Base64 e hexadecimal não exigem escape.
        var signed = $$"""{"body":"{{body}}","integratedTime":{{integrated}},"logID":"{{Convert.ToHexStringLower(Convert.FromBase64String(logId))}}","logIndex":{{index}}}""";
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(publicKey, out _);
        if (!key.VerifyData(Encoding.UTF8.GetBytes(signed), timestamp.GetBytesFromBase64(), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new AttestationException("A assinatura do log de transparência não confere.");

        // O registro assinado pelo log precisa ser desta atestação, e não de outra qualquer.
        using var record = JsonDocument.Parse(Convert.FromBase64String(body));
        if (record.RootElement.GetProperty("kind").GetString() != "dsse") return null;
        var spec = record.RootElement.GetProperty("spec");
        var logged = spec.GetProperty("signatures")[0];
        var loggedCertificate = X509Certificate2.CreateFromPem(Encoding.UTF8.GetString(logged.GetProperty("verifier").GetBytesFromBase64()));
        if (!string.Equals(spec.GetProperty("payloadHash").GetProperty("value").GetString(), Convert.ToHexStringLower(SHA256.HashData(payload)), StringComparison.OrdinalIgnoreCase)
            || !logged.GetProperty("signature").GetBytesFromBase64().AsSpan().SequenceEqual(signature)
            || !loggedCertificate.RawData.AsSpan().SequenceEqual(leaf.RawData))
            throw new AttestationException("O registro de transparência pertence a outra atestação.");
        return DateTimeOffset.FromUnixTimeSeconds(integrated);
    }

    private DateTimeOffset? TimestampAuthorityTime(byte[] response, byte[] signature)
    {
        // TimeStampResp ::= SEQUENCE { status, timeStampToken }. Decodificado aqui porque não há a requisição original.
        var reader = new AsnReader(response, AsnEncodingRules.BER).ReadSequence();
        reader.ReadSequence();
        if (!Rfc3161TimestampToken.TryDecode(reader.ReadEncodedValue(), out var token, out _)) return null;
        foreach (var chain in trust.TimestampAuthorities)
        {
            if (!token.VerifySignatureForData(signature, out var signer, [.. chain])) continue;
            if (IsChainValid(signer, chain, token.TokenInfo.Timestamp, "1.3.6.1.5.5.7.3.8")) return token.TokenInfo.Timestamp;
        }

        throw new AttestationException("O carimbo de tempo não confere.");
    }

    private void VerifyChain(X509Certificate2 leaf, DateTimeOffset signedAt)
    {
        if (!trust.CertificateAuthorities.Any(chain => IsChainValid(leaf, chain, signedAt, "1.3.6.1.5.5.7.3.3")))
            throw new AttestationException("O certificado não foi emitido por uma autoridade confiável ou estava fora da validade.");
    }

    private static bool IsChainValid(X509Certificate2 leaf, IReadOnlyList<X509Certificate2> authorities, DateTimeOffset at, string usage)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // Certificados do Fulcio duram 10 minutos e não têm revogação.
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationTime = at.LocalDateTime;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(usage));
        foreach (var authority in authorities)
        {
            if (authority.SubjectName.RawData.AsSpan().SequenceEqual(authority.IssuerName.RawData)) chain.ChainPolicy.CustomTrustStore.Add(authority);
            else chain.ChainPolicy.ExtraStore.Add(authority);
        }

        return chain.ChainPolicy.CustomTrustStore.Count > 0 && chain.Build(leaf);
    }

    private static void VerifyIdentity(X509Certificate2 leaf, SignerIdentity expected)
    {
        Require("identidade do workflow", SubjectUri(leaf), expected.WorkflowUri);
        Require("emissor", Extension(leaf, "1.3.6.1.4.1.57264.1.8"), SignerIdentity.Issuer);
        Require("ambiente de compilação", Extension(leaf, "1.3.6.1.4.1.57264.1.11"), "github-hosted");
        // Os identificadores numéricos não mudam nem são reutilizados, mesmo que o nome da conta seja abandonado e registrado por outra pessoa.
        Require("repositório", Extension(leaf, "1.3.6.1.4.1.57264.1.15"), expected.RepositoryId);
        Require("proprietário do repositório", Extension(leaf, "1.3.6.1.4.1.57264.1.17"), expected.OwnerId);

        static void Require(string what, string? actual, string wanted)
        {
            if (!string.Equals(actual, wanted, StringComparison.Ordinal)) throw new AttestationException($"Assinante não autorizado ({what}: {actual ?? "ausente"}).");
        }
    }

    private static string? SubjectUri(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions["2.5.29.17"];
        if (extension is null) return null;
        var names = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
        var uriTag = new Asn1Tag(TagClass.ContextSpecific, 6);
        string? uri = null;
        while (names.HasData)
        {
            if (names.PeekTag() != uriTag || uri is not null) return null; // Exige um único nome, do tipo URI.
            uri = names.ReadCharacterString(UniversalTagNumber.IA5String, uriTag);
        }

        return uri;
    }

    private static string? Extension(X509Certificate2 certificate, string oid) =>
        certificate.Extensions[oid] is { } extension ? new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadCharacterString(UniversalTagNumber.UTF8String) : null;

    internal static byte[] PreAuthenticationEncoding(byte[] payload) =>
        [.. Encoding.UTF8.GetBytes($"DSSEv1 {PayloadType.Length} {PayloadType} {payload.Length} "), .. payload];

    private static Dictionary<string, string> Subjects(byte[] payload)
    {
        using var statement = JsonDocument.Parse(payload);
        return statement.RootElement.GetProperty("subject").EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => s.GetProperty("digest").GetProperty("sha256").GetString()!.ToLowerInvariant(), StringComparer.Ordinal);
    }

    // O protobuf em JSON representa int64 como texto; aceita as duas formas.
    private static long Integer(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? long.Parse(element.GetString()!, NumberStyles.None, CultureInfo.InvariantCulture) : element.GetInt64();
}
