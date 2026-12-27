namespace T9Boost.Core.StartMenu;

public enum StartStyle
{
    /// <summary>O menu do próprio Windows. O T9Boost não observa nada.</summary>
    Original,

    /// <summary>Pesquisa e favoritos.</summary>
    Glass,

    /// <summary>Todos os apps à vista.</summary>
    Columns,

    /// <summary>Hora, clima e música.</summary>
    Panel,

    /// <summary>Tudo grande.</summary>
    FullScreen,

    /// <summary>Abriu, jogou.</summary>
    Games,
}

public sealed record StartMenuSettings
{
    public StartStyle Style { get; init; } = StartStyle.Original;

    /// <summary>O usuário pediu os menus em movimento mesmo com as animações do Windows desligadas.</summary>
    public bool AlwaysAnimated { get; init; }

    /// <summary>Aplicativos fixados, na ordem. Nulo enquanto os do Windows ainda não foram trazidos.</summary>
    public IReadOnlyList<string>? Pins { get; init; }

    /// <summary>Jogos da coluna do Painel, na ordem escolhida. Nulo enquanto o usuário não mexe nela: valem os de <see cref="StartGames.First"/>.</summary>
    public IReadOnlyList<string>? Games { get; init; }

    /// <summary>Ícones escolhidos à mão: a chave do aplicativo ou do jogo e o nome da cópia da imagem, na pasta do T9Boost.</summary>
    public IReadOnlyDictionary<string, string> Icons { get; init; } = new Dictionary<string, string>();
}
