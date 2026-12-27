using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using T9Boost.Core.Common;
using T9Boost.Core.Glass;

namespace T9Boost.Windows.Glass;

/// <summary>Falha com explicação pronta para o usuário.</summary>
public sealed class GlassException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Baixa somente o que está no catálogo e só entrega o arquivo depois de conferir o conteúdo.</summary>
internal sealed class GlassFiles(HttpClient http)
{
    private const string Offline = "Não foi possível baixar os componentes. Confira a internet e tente de novo. Nada foi alterado.";

    public static bool Matches(string file, string sha256)
    {
        if (!File.Exists(file)) return false;
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)) == sha256;
    }

    public async Task DownloadAsync(Uri address, string sha256, string target, long limit, CancellationToken cancellation)
    {
        if (Matches(target, sha256)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".parte";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var file = File.Create(partial))
            {
                var buffer = new byte[128 * 1024];
                for (int read; (read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0;)
                {
                    if (file.Length + read > limit) throw new GlassException("O arquivo baixado não é o esperado e foi descartado. Nada foi alterado.");
                    await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                }
            }

            if (!Matches(partial, sha256)) throw new GlassException("O arquivo baixado não confere com o original e foi descartado. Nada foi alterado.");
            File.Move(partial, target, overwrite: true);
        }
        catch (Exception e) when (e is HttpRequestException or IOException { InnerException: System.Net.Sockets.SocketException } || e is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            LocalLog.Error($"Download de {address}", e);
            throw new GlassException(Offline, e);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <summary>Módulos e bibliotecas na pasta em que o motor os procura. O que já está lá e confere não é baixado de novo.</summary>
    /// <returns>Os módulos dispensáveis que não puderam ser baixados: sem eles, a barra fica na altura do Windows ou sem zoom.</returns>
    public async Task<IReadOnlyList<GlassModule>> PrepareModulesAsync(string engineData, string compilerPath, IEnumerable<GlassModule> modules, CancellationToken cancellation)
    {
        var arm = WindhawkLocator.IsArm64;
        var folder = Path.Combine(engineData, "Mods", arm ? "arm64" : "64");
        Directory.CreateDirectory(folder);
        var libraries = Path.Combine(compilerPath, arm ? "aarch64-w64-mingw32" : "x86_64-w64-mingw32", "bin");
        foreach (var (source, target) in GlassCatalog.Libraries)
            if (!File.Exists(Path.Combine(folder, target))) File.Copy(Path.Combine(libraries, source), Path.Combine(folder, target));
        var missing = new List<GlassModule>();
        foreach (var module in modules)
        {
            try
            {
                await PrepareAsync(module, arm, Path.Combine(folder, module.FileName), cancellation).ConfigureAwait(false);
            }
            catch (GlassException e) when (GlassCatalog.IsOptional(module))
            {
                LocalLog.Error($"Windows Glass: a barra fica sem {module.Id}.", e);
                missing.Add(module);
            }
        }

        return missing;
    }

    private async Task PrepareAsync(GlassModule module, bool arm, string target, CancellationToken cancellation)
    {
        if (module.Build is null)
        {
            await DownloadAsync(module.Address(arm), module.Sha256(arm), target, 32_000_000, cancellation).ConfigureAwait(false);
            return;
        }

        if (Matches(target, module.Sha256(arm))) return;
        var pending = target + ".parte";
        try
        {
            using (var source = typeof(GlassFiles).Assembly.GetManifestResourceStream($"Modulos/barra-{(arm ? "arm64" : "64")}.dll") ?? throw new GlassException("O componente do T9Boost não veio com o aplicativo. Nada foi alterado."))
            await using (var file = File.Create(pending))
                await source.CopyToAsync(file, cancellation).ConfigureAwait(false);
            if (!Matches(pending, module.Sha256(arm))) throw new GlassException("O componente do T9Boost não é o esperado e foi descartado. Nada foi alterado.");
            File.Move(pending, target, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GlassException("Não foi possível gravar o componente do T9Boost. Nada foi alterado.", e);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    /// <summary>Remove a biblioteca de um módulo. Se ainda estiver em uso, ela sai na próxima oportunidade.</summary>
    public static void DeleteModule(string engineData, GlassModule module)
    {
        var file = Path.Combine(engineData, "Mods", WindhawkLocator.IsArm64 ? "arm64" : "64", module.FileName);
        if (!File.Exists(file)) return;
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LocalLog.Info($"{module.FileName} ainda está em uso.");
        }
    }
}

/// <summary>Confere a assinatura digital de um executável pela função oficial do Windows.</summary>
internal static unsafe partial class Signature
{
    private static readonly Guid GenericVerify = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static bool IsValid(string file, string signer)
    {
        fixed (char* path = file)
        {
            var information = new FileInfo { Size = (uint)sizeof(FileInfo), Path = path };
            var data = new TrustData { Size = (uint)sizeof(TrustData), Interface = 2, Choice = 1, File = &information, State = 1 };
            var trusted = WinVerifyTrust(-1, GenericVerify, &data) == 0;
            data.State = 2;
            _ = WinVerifyTrust(-1, GenericVerify, &data);
            if (!trusted) return false;
        }

#pragma warning disable SYSLIB0057 // Não há outra forma no .NET de ler o certificado embutido em um executável.
        using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
        return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false) == signer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public uint Size;
        public char* Path;
        public nint Handle;
        public Guid* Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyData, SipData;
        public uint Interface, Revocation, Choice;
        public FileInfo* File;
        public uint State;
        public nint StateData, Url;
        public uint Flags, Context;
        public nint SignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(nint window, in Guid action, TrustData* data);
}
