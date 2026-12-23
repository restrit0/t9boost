namespace T9Boost.Core.Common;

/// <summary>Locais de dados do próprio T9Boost. Tudo é local; nada é enviado para fora do computador.</summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(DataDirectory);
    }

    public static AppPaths Default { get; } = new(
        Environment.GetEnvironmentVariable("T9BOOST_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "T9Boost"));

    public string DataDirectory { get; }
    public string DatabaseFile => Path.Combine(DataDirectory, "t9boost.db");
    public string LogDirectory => Path.Combine(DataDirectory, "logs");
    public string UpdatesDirectory => Path.Combine(DataDirectory, "updates");
    public string LocalQuarantine => Path.Combine(DataDirectory, "Quarentena");
}
