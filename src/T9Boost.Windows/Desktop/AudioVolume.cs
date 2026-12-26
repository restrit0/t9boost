using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace T9Boost.Windows.Desktop;

/// <param name="Level">De 0 a 1, na mesma escala do controle do Windows.</param>
public sealed record VolumeReading(double Level, bool IsMuted, string Device);

/// <summary>Volume do dispositivo de som padrão, pela interface oficial Core Audio. Avisa quando qualquer programa ou tecla muda o volume.</summary>
public sealed partial class AudioVolume : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Callback _callback;
    private readonly IMMDeviceEnumerator? _devices;
    private IAudioEndpointVolume? _volume;
    private string _id = "", _name = "";

    public AudioVolume()
    {
        _callback = new(() => Changed?.Invoke());
        const uint inProcess = 1;
        if (CoCreateInstance(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, inProcess, typeof(IMMDeviceEnumerator).GUID, out _devices) < 0) _devices = null;
    }

    /// <summary>Chega de uma linha do Windows.</summary>
    public event Action? Changed;

    /// <summary>Nulo sem dispositivo de som.</summary>
    public VolumeReading? Read()
    {
        lock (_gate)
        {
            if (Connect() is not { } volume || volume.GetMasterVolumeLevelScalar(out var level) < 0 || volume.GetMute(out var muted) < 0) return null;
            return new(level, muted != 0, _name);
        }
    }

    public bool Set(double level)
    {
        lock (_gate)
        {
            if (Connect() is not { } volume || volume.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), 0) < 0) return false;
            // Como no Windows: aumentar o volume tira do mudo.
            return level <= 0 || volume.SetMute(0, 0) >= 0;
        }
    }

    public bool Mute(bool muted)
    {
        lock (_gate) return Connect()?.SetMute(muted ? 1 : 0, 0) >= 0;
    }

    public void Dispose()
    {
        lock (_gate) Disconnect();
    }

    /// <summary>O dispositivo padrão pode mudar a qualquer momento, como ao ligar um fone.</summary>
    private IAudioEndpointVolume? Connect()
    {
        const int render = 0, multimedia = 1;
        if (_devices is null || _devices.GetDefaultAudioEndpoint(render, multimedia, out var device) < 0 || device is null || device.GetId(out var id) < 0)
        {
            Disconnect();
            return null;
        }

        if (id == _id && _volume is not null) return _volume;
        Disconnect();
        const uint inProcess = 1;
        if (device.Activate(typeof(IAudioEndpointVolume).GUID, inProcess, 0, out var created) < 0 || created is not IAudioEndpointVolume volume) return null;
        volume.RegisterControlChangeNotify(_callback);
        (_volume, _id, _name) = (volume, id, NameOf(device));
        return volume;
    }

    private void Disconnect()
    {
        _volume?.UnregisterControlChangeNotify(_callback);
        (_volume, _id) = (null, "");
    }

    private static unsafe string NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) < 0 || store is null) return "";
        var key = new PropertyKey { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        var value = default(Variant);
        const ushort text = 31;
        if (store.GetValue(&key, &value) < 0) return "";
        var name = value.Type == text ? new string((char*)value.Pointer) : "";
        _ = PropVariantClear(&value);
        return name;
    }

    [GeneratedComClass]
    internal sealed partial class Callback(Action changed) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint data)
        {
            changed();
            return 0;
        }
    }

    internal struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Variant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public nint Pointer, Extra;
    }

    [GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    internal partial interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    internal partial interface IMMDevice
    {
        [PreserveSig] int Activate(in Guid id, uint context, nint parameters, [MarshalAs(UnmanagedType.Interface)] out object? created);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore? store);
        [PreserveSig] int GetId(out string id);
    }

    [GeneratedComInterface, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    internal unsafe partial interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, PropertyKey* key);
        [PreserveSig] int GetValue(PropertyKey* key, Variant* value);
    }

    [GeneratedComInterface, Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    internal partial interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(nint data);
    }

    [GeneratedComInterface, Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    internal partial interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, nint context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, nint context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, nint context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, nint context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute(int muted, nint context);
        [PreserveSig] int GetMute(out int muted);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid id, out IMMDeviceEnumerator? created);

    [LibraryImport("ole32.dll")]
    private static unsafe partial int PropVariantClear(Variant* value);
}
