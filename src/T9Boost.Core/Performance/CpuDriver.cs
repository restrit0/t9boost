namespace T9Boost.Core.Performance;

public enum CpuDriverStatus
{
    Missing,

    /// <summary>Uma versão antiga, instalada por outro programa. O T9Boost não a usa nem a troca.</summary>
    Outdated,
    Ready,
}

/// <summary>
/// Único driver que o T9Boost sabe instalar: o PawnIO, de código aberto, com o driver assinado pela Microsoft. Nunca é redistribuído:
/// vem do endereço oficial, com versão e hash fixados aqui. Trocar a versão exige novo hash e o ciclo de testes do instalador.
/// </summary>
public static class CpuDriver
{
    public const string Name = "PawnIO";
    public const string Signer = "namazso.eu";
    public const string Sha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    public const long MaximumSize = 8_000_000;

    public static readonly Version Version = new(2, 2, 0);
    public static readonly Uri Address = new("https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe");

    /// <summary>As versões anteriores eram recusadas por alguns sistemas anticheat.</summary>
    public static readonly Version Minimum = new(2, 1, 0);

    /// <param name="registered">Versão registrada em aplicativos instalados; nula quando não há.</param>
    public static CpuDriverStatus Classify(string? registered) =>
        !Version.TryParse(registered, out var version) ? CpuDriverStatus.Missing : version < Minimum ? CpuDriverStatus.Outdated : CpuDriverStatus.Ready;
}
