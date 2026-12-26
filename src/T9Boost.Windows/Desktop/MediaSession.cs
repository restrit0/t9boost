using System.Runtime.InteropServices;
using T9Boost.Core.Common;

namespace T9Boost.Windows.Desktop;

/// <param name="Cover">Capa informada pelo aplicativo, no formato original; nulo quando ele não informa.</param>
public sealed record MediaReading(string Title, string Artist, bool IsPlaying, bool CanToggle, bool CanNext, bool CanPrevious, byte[]? Cover);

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
    private static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245"), AsyncInfo = new("00000036-0000-0000-c000-000000000046"), ComStream = new("0000000c-0000-0000-c000-000000000046");

    private readonly Lock _gate = new();
    private void* _manager;
    private bool _unavailable;
    private (string Key, byte[]? Cover) _cover = ("", null);

    /// <summary>Nulo quando nenhum aplicativo está reproduzindo ou o Windows não oferece a informação.</summary>
    public MediaReading? Read()
    {
        lock (_gate)
        {
            void* session = Current(), properties = null, playback = null, controls = null;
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
                return new(title, artist, status == playing, Flag(controls, 16), Flag(controls, 12), Flag(controls, 13), _cover.Cover);
            }
            finally
            {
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
        void* factory = null;
        nint name = 0;
        try
        {
            if (WindowsCreateString(ManagerClass, ManagerClass.Length, &name) < 0) return null;
            var id = ManagerStatics;
            var result = RoGetActivationFactory(name, &id, &factory);
            if (result < 0)
            {
                LocalLog.Info($"Informações de mídia indisponíveis neste Windows: 0x{result:X8}.");
                _unavailable = true;
                return null;
            }

            return Await(factory, 6);
        }
        finally
        {
            Release(factory);
            _ = WindowsDeleteString(name);
        }
    }

    /// <summary>Chama um método assíncrono sem parâmetros e espera o resultado por no máximo dois segundos.</summary>
    private static void* Await(void* target, int slot)
    {
        void* operation = null, info = null, result = null;
        try
        {
            if (Get(target, slot, &operation) < 0 || operation is null) return null;
            var id = AsyncInfo;
            if (((delegate* unmanaged<void*, Guid*, void**, int>)(*(void***)operation)[0])(operation, &id, &info) < 0) return null;
            const int started = 0, completed = 1;
            var status = started;
            for (var i = 0; i < 200 && Get(info, 7, &status) >= 0 && status == started; i++) Thread.Sleep(10);
            if (status == completed) return Get(operation, 8, &result) >= 0 ? result : null;
            _ = ((delegate* unmanaged<void*, int>)(*(void***)info)[9])(info);
            return null;
        }
        finally
        {
            Release(info);
            Release(operation);
        }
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

    private static int Get(void* target, int slot, void* result) => ((delegate* unmanaged<void*, void*, int>)(*(void***)target)[slot])(target, result);

    private static bool Flag(void* target, int slot)
    {
        byte value = 0;
        return target is not null && Get(target, slot, &value) >= 0 && value != 0;
    }

    private static string Text(void* target, int slot)
    {
        nint text = 0;
        if (Get(target, slot, &text) < 0) return "";
        uint length;
        var value = new string(WindowsGetStringRawBuffer(text, &length));
        _ = WindowsDeleteString(text);
        return value.Trim();
    }

    private static void Release(void* target)
    {
        if (target is not null) ((delegate* unmanaged<void*, uint>)(*(void***)target)[2])(target);
    }

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, int length, nint* result);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);

    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint text, uint* length);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint name, Guid* id, void** factory);

    [LibraryImport("shcore.dll")]
    private static partial int CreateStreamOverRandomAccessStream(void* stream, Guid* id, void** result);
}
