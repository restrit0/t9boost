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

    /// <summary>Aplicativos fixados, na ordem. Nulo enquanto os do Windows ainda não foram trazidos.</summary>
    public IReadOnlyList<string>? Pins { get; init; }
}
