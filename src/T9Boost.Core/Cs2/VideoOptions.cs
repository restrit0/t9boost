using System.Globalization;

namespace T9Boost.Core.Cs2;

/// <summary>Uma opção do menu de vídeo e os valores que o próprio menu oferece.</summary>
public sealed record VideoOption(string Key, string Name, IReadOnlyList<(string Value, string Label)> Values)
{
    public string LabelOf(string? value) => value is null ? "Não disponível" : Values.FirstOrDefault(v => v.Value == value).Label ?? value;
    public bool Accepts(string value) => Values.Any(v => v.Value == value);
}

/// <summary>
/// Chaves e valores conferidos no menu e nas predefinições do Counter-Strike 2 1.42.0.2 (dezembro de 2026). Fontes em docs/CS2-BOOST.md.
/// Resolução, proporção, modo de tela e cor são preferências pessoais: o T9Boost lê, mas não as altera.
/// </summary>
public static class VideoOptions
{
    public const string VSync = "setting.mat_vsync", Reflex = "setting.r_low_latency", Msaa = "setting.msaa_samples", Cmaa = "setting.r_csgo_cmaa_enable", Shadows = "setting.videocfg_shadow_quality",
        DynamicShadows = "setting.videocfg_dynamic_shadows", Textures = "setting.videocfg_texture_detail", Filtering = "setting.r_texturefilteringquality", Shaders = "setting.shaderquality",
        Particles = "setting.videocfg_particle_detail", Occlusion = "setting.videocfg_ao_detail", Parallax = "setting.videocfg_parallax_detail", Hdr = "setting.videocfg_hdr_detail", Fsr = "setting.videocfg_fsr_detail";

    private static readonly (string, string)[] Switch = [("0", "Desligado"), ("1", "Ligado")], Quality = [("0", "Baixa"), ("1", "Média"), ("2", "Alta"), ("3", "Muito alta")];

    public static IReadOnlyList<VideoOption> All { get; } =
    [
        new(Reflex, "NVIDIA Reflex", [("0", "Desligado"), ("1", "Ligado"), ("2", "Ligado + Boost")]),
        new(VSync, "Sincronização vertical", Switch),
        new(Msaa, "Suavização MSAA", [("0", "Sem MSAA"), ("2", "2x"), ("4", "4x"), ("8", "8x")]),
        new(Cmaa, "Suavização CMAA2", Switch),
        new(Shadows, "Qualidade das sombras", Quality),
        new(DynamicShadows, "Sombras dinâmicas", [("0", "Só do sol"), ("1", "Todas")]),
        new(Textures, "Modelos e texturas", Quality[..3]),
        new(Filtering, "Filtragem de texturas", [("0", "Bilinear"), ("1", "Trilinear"), ("2", "Anisotrópica 2x"), ("3", "Anisotrópica 4x"), ("4", "Anisotrópica 8x"), ("5", "Anisotrópica 16x")]),
        new(Shaders, "Detalhes de shaders", [("0", "Baixo"), ("1", "Alto")]),
        new(Particles, "Detalhes de partículas", Quality),
        new(Occlusion, "Oclusão de ambiente", [("0", "Desligada"), ("2", "Média"), ("3", "Alta")]),
        new(Parallax, "Relevo das superfícies", Switch),
        new(Hdr, "HDR", [("3", "Desempenho"), ("-1", "Qualidade")]),
        new(Fsr, "FidelityFX Super Resolution", [("0", "Desligado"), ("1", "Ultraqualidade"), ("2", "Qualidade"), ("3", "Equilibrado"), ("4", "Desempenho")]),
    ];

    public static VideoOption? Find(string key) => All.FirstOrDefault(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}

public enum DisplayMode
{
    Unknown,
    Windowed,
    FullScreen,
    Borderless,
}

/// <summary>O que o arquivo de vídeo do jogo diz agora. Uma chave ausente fica nula, e nunca recebe um valor presumido.</summary>
public sealed record VideoSettings(IReadOnlyDictionary<string, string> Values)
{
    public static readonly VideoSettings Empty = new(new Dictionary<string, string>());

    public static VideoSettings Of(ValveDocument document) => new(document.Keys.Where(k => k.StartsWith("setting.", StringComparison.OrdinalIgnoreCase)).ToDictionary(k => k, k => document[k]!, StringComparer.OrdinalIgnoreCase));

    public string? this[string key] => Values.GetValueOrDefault(key);
    public int? Width => Number("setting.defaultres");
    public int? Height => Number("setting.defaultresheight");
    public string? Resolution => Width is > 0 and var w && Height is > 0 and var h ? $"{w} × {h}" : null;

    public double? RefreshHz => Number("setting.refreshrate_numerator") is > 0 and var n && Number("setting.refreshrate_denominator") is > 0 and var d ? (double)n / d : null;

    public string? AspectRatio => this["setting.aspectratiomode"] switch { "0" => "4:3", "1" => "16:9", "2" => "16:10", _ => null };

    public DisplayMode Mode => (this["setting.fullscreen"], this["setting.nowindowborder"]) switch { ("1", _) => DisplayMode.FullScreen, ("0", "1") => DisplayMode.Borderless, ("0", _) => DisplayMode.Windowed, _ => DisplayMode.Unknown };

    public bool Is(string key, string value) => this[key] == value;

    private int? Number(string key) => int.TryParse(this[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
}
