using System.Runtime.InteropServices;
using static T9Boost.Windows.Desktop.WinRt;

namespace T9Boost.Windows.Desktop;

/// <param name="Cover">Capa informada pelo aplicativo, no formato original; nulo quando ele não informa.</param>
/// <param name="Position">Momento da reprodução; nulo quando o aplicativo não informa.</param>
public sealed record MediaReading(string Title, string Artist, bool IsPlaying, bool CanToggle, bool CanNext, bool CanPrevious, byte[]? Cover, TimeSpan? Position = null, TimeSpan? Duration = null);

public enum MediaCommand
{
    Toggle,
    Next,
    Previous,
}

/// <summary>
/// Música ou vídeo em reprodução, pela mesma interface do Windows que alimenta os controles de mídia do volume
/// (Windows.Media.Control). Chamada diretamente, para não carregar os 25 MB da projeção do SDK. Use fora da linha da interface.
/// </summary>
public sealed unsafe partial class MediaSession : IDisposable
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private const int MaximumCover = 4 * 1024 * 1024;
    private static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245"), ComStream = new("0000000c-0000-0000-c000-000000000046");

    private readonly Lock _gate = new();
    private void* _manager;
    private bool _unavailable;
    private (string Key, byte[]? Cover) _cover = ("", null);

    /// <summary>Nulo quando nenhum aplicativo está reproduzindo ou o Windows não oferece a informação.</summary>
    public MediaReading? Read()
    {
        lock (_gate)
        {
            void* session = Current(), properties = null, playback = null, controls = null, timeline = null;
            if (session is null) return null;
            try
            {
                properties = Await(session, 7);
                if (properties is null || Get(session, 9, &playback) < 0 || playback is null) return null;
                string title = Text(properties, 6), artist = Text(properties, 9);
                if (title.Length == 0 && artist.Length == 0) return null;
                var status = 0;
                _ = Get(playback, 7, &status);
                _ = Get(playback, 6, &controls);
                var key = $"{title}\n{artist}\n{Text(properties, 10)}";
                // Alguns aplicativos informam a capa um pouco depois do título: tenta de novo enquanto não vier.
                if (_cover.Key != key || _cover.Cover is null) _cover = (key, Cover(properties));
                const int playing = 4;
                _ = Get(session, 8, &timeline);
                var (position, duration) = Timeline(timeline, status == playing);
                return new(title, artist, status == playing, Flag(controls, 16), Flag(controls, 12), Flag(controls, 13), _cover.Cover, position, duration);
            }
            finally
            {
                Release(timeline);
                Release(controls);
                Release(playback);
                Release(properties);
                Release(session);
            }
        }
    }

    public void Send(MediaCommand command)
    {
        lock (_gate)
        {
            var session = Current();
            if (session is null) return;
            void* operation = null;
            _ = Get(session, command switch { MediaCommand.Toggle => 20, MediaCommand.Next => 16, _ => 17 }, &operation);
            Release(operation);
            Release(session);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            Release(_manager);
            _manager = null;
            _unavailable = true;
        }
    }

    private void* Current()
    {
        if (_unavailable) return null;
        void* session = null;
        if (_manager is null) _manager = Connect();
        if (_manager is null) return null;
        if (Get(_manager, 6, &session) >= 0) return session;
        // O serviço de mídia do Windows foi reiniciado: conecta de novo na próxima leitura.
        Release(_manager);
        _manager = null;
        return null;
    }

    private void* Connect()
    {
        var factory = Factory(ManagerClass, ManagerStatics);
        if (factory is null)
        {
            _unavailable = true;
            return null;
        }

        try
        {
            return Await(factory, 6);
        }
        finally
        {
            Release(factory);
        }
    }

    /// <summary>O aplicativo informa a posição de tempos em tempos: durante a reprodução, soma o que já passou desde o último aviso.</summary>
    private static (TimeSpan? Position, TimeSpan? Duration) Timeline(void* timeline, bool playing)
    {
        long start = 0, end = 0, position = 0, updated = 0;
        if (timeline is null || Get(timeline, 6, &start) < 0 || Get(timeline, 7, &end) < 0 || Get(timeline, 10, &position) < 0 || Get(timeline, 11, &updated) < 0 || end <= start) return (null, null);
        var passed = playing && updated > 0 ? DateTime.UtcNow.ToFileTimeUtc() - updated : 0;
        return (TimeSpan.FromTicks(Math.Clamp(position - start + (passed is > 0 and < TimeSpan.TicksPerDay ? passed : 0), 0, end - start)), TimeSpan.FromTicks(end - start));
    }

    private static byte[]? Cover(void* properties)
    {
        void* reference = null, stream = null, reader = null;
        try
        {
            if (Get(properties, 15, &reference) < 0 || reference is null || (stream = Await(reference, 6)) is null) return null;
            var id = ComStream;
            if (CreateStreamOverRandomAccessStream(stream, &id, &reader) < 0) return null;
            using var copy = new MemoryStream();
            var block = new byte[16 * 1024];
            fixed (byte* start = block)
            {
                while (copy.Length <= MaximumCover)
                {
                    uint read = 0;
                    if (((delegate* unmanaged<void*, void*, uint, uint*, int>)(*(void***)reader)[3])(reader, start, (uint)block.Length, &read) < 0) return null;
                    if (read == 0) return copy.Length > 0 ? copy.ToArray() : null;
                    copy.Write(block, 0, (int)read);
                }
            }

            return null;
        }
        finally
        {
            Release(reader);
            Release(stream);
            Release(reference);
        }
    }

    [LibraryImport("shcore.dll")]
    private static partial int CreateStreamOverRandomAccessStream(void* stream, Guid* id, void** result);
}
