using System.Globalization;

namespace T9Boost.Core.Common;

/// <summary>
/// Log local com rotação diária e limite de tamanho. O nome do usuário é removido dos caminhos
/// para que o arquivo possa ser compartilhado em um pedido de suporte sem expor informação pessoal.
/// </summary>
public static class LocalLog
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private const int KeepFiles = 7;
    private static readonly Lock Gate = new();
    private static string? _directory;
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static void Initialize(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var old in new DirectoryInfo(directory).GetFiles("t9boost-*.log").OrderByDescending(f => f.Name).Skip(KeepFiles)) old.Delete();
            _directory = directory;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _directory = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("AVISO", message);
    public static void Error(string message, Exception? error = null) => Write("ERRO", error is null ? message : $"{message} | {error}");

    public static string Redact(string text) =>
        Profile.Length > 3 ? text.Replace(Profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : text;

    private static void Write(string level, string message)
    {
        if (_directory is null) return;
        try
        {
            var now = DateTime.Now;
            var file = Path.Combine(_directory, $"t9boost-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");
            lock (Gate)
            {
                if (File.Exists(file) && new FileInfo(file).Length > MaxFileBytes) return;
                File.AppendAllText(file, $"{now:HH:mm:ss.fff} [{level}] {Redact(message)}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Falha de log nunca deve interromper uma operação.
        }
    }
}
