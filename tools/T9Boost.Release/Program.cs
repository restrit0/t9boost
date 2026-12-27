using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using T9Boost.Core.Common;
using T9Boost.Core.Updates;

// Ferramenta usada somente pelo pipeline de publicação. Reaproveita o código do aplicativo para que
// o manifesto publicado seja conferido pelo mesmo verificador que roda no computador do usuário.
const int minimumWindowsBuild = 22000;
var version = SemVersion.Parse(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);

try
{
    switch (args)
    {
        case ["versao"]:
            Console.WriteLine(version);
            return 0;
        case ["conferir-tag", var tag]:
            return tag == $"v{version}" ? 0 : Fail($"A tag {tag} não corresponde à versão {version} de Directory.Build.props.");
        case ["notas", var changelog]:
            Console.WriteLine(Notes(File.ReadAllLines(changelog)));
            return 0;
        case ["manifesto", var directory]:
        {
            var installer = Path.Combine(directory, UpdateService.InstallerName);
            await using var stream = File.OpenRead(installer);
            var manifest = new UpdateManifest(1, version.ToString(), DateTime.UtcNow, minimumWindowsBuild, UpdateService.InstallerName, stream.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream)));
            await File.WriteAllBytesAsync(Path.Combine(directory, UpdateService.ManifestName), JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJson.Default.UpdateManifest));
            Console.WriteLine($"{manifest.InstallerSha256}  {manifest.InstallerName}");
            return 0;
        }

        case ["verificar", var directory]:
        {
            var manifest = UpdateService.VerifyManifest(await File.ReadAllBytesAsync(Path.Combine(directory, UpdateService.ManifestName)), await File.ReadAllBytesAsync(Path.Combine(directory, UpdateService.AttestationName)),
                version, new AttestationVerifier(TrustedRoot.LoadEmbedded()), UpdateService.IdentityFor(version));
            await using var stream = File.OpenRead(Path.Combine(directory, UpdateService.InstallerName));
            if (stream.Length != manifest.InstallerSize || Convert.ToHexStringLower(await SHA256.HashDataAsync(stream)) != manifest.InstallerSha256) return Fail("O instalador não confere com o manifesto.");
            Console.WriteLine($"Autenticidade comprovada: T9Boost {manifest.Version}, {manifest.InstallerSha256}");
            return 0;
        }

        // O caminho inteiro do aplicativo, como se a versão publicada antes desta estivesse instalada: achar, baixar e comprovar.
        case ["atualizar", var directory]:
        {
            var verifier = new AttestationVerifier(TrustedRoot.LoadEmbedded());
            using var http = UpdateService.CreateHttpClient(version);
            var previous = (await new UpdateService(http, verifier, directory, version).ListAsync(default)).FirstOrDefault(r => r.Version < version)?.Version;
            if (previous is null) return Fail("Não há uma versão anterior publicada para partir dela.");
            var updater = new UpdateService(http, verifier, directory, previous);
            var found = await updater.CheckAsync(includePreReleases: true, default);
            if (found?.Version != version) return Fail($"A versão {previous} encontrou {found?.Version.ToString() ?? "nada"}, e não a {version}.");
            using var installer = await updater.DownloadAsync(found, null, default);
            Console.WriteLine($"A versão {previous} encontra, baixa e comprova a {installer.Version}.");
            return 0;
        }

        default:
            return Fail("Uso: versao | conferir-tag <tag> | notas <CHANGELOG.md> | manifesto <pasta> | verificar <pasta> | atualizar <pasta>");
    }
}
catch (UpdateException e)
{
    return Fail(e.Message);
}

int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

string Notes(string[] lines)
{
    var section = lines.SkipWhile(l => !l.StartsWith($"## {version}", StringComparison.Ordinal)).Skip(1).TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal)).ToList();
    var text = string.Join('\n', section).Trim();
    return text.Length > 0 ? text : throw new UpdateException($"O CHANGELOG.md não descreve a versão {version}.");
}
