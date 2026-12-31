using System.Runtime.InteropServices;
using T9Boost.Core.GpuBoost;

namespace T9Boost.Windows;

/// <summary>
/// "Taxa máxima de quadros" do Painel de Controle da NVIDIA, pela NVAPI, a biblioteca oficial instalada com o driver. Só o perfil do
/// programa pedido é alterado, nunca o global, e só este ajuste. O processo do jogo não é aberto. Constantes e estruturas vêm do nvapi.h.
/// </summary>
public sealed unsafe class NvidiaLimiter : IFrameLimiter
{
    private const uint FrameRateLimit = 0x10835002; // FRL_FPS_ID
    private const int NotFound = -166, ProfileNotFound = -163, SettingNotFound = -160, NeedsAdministrator = -137, NoDevice = -6;
    private const string OwnProfile = "T9Boost: Counter-Strike 2";

    private readonly Lock _gate = new();
    private delegate* unmanaged[Cdecl]<uint, void*> _query;
    private bool _opened;
    private string? _problem;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct Profile
    {
        public uint Version;
        public fixed char Name[2048];
        public uint GpuSupport, IsPredefined, Applications, Settings;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct Application
    {
        public uint Version, IsPredefined;
        public fixed char Name[2048];
        public fixed char FriendlyName[2048];
        public fixed char Launcher[2048];
    }

    /// <summary>As duas uniões têm 4.100 bytes: o maior membro é um valor binário de 4.096 bytes com o tamanho antes.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct Setting
    {
        public uint Version;
        public fixed char Name[2048];
        public uint Id, Type, Location, IsCurrentPredefined, IsPredefinedValid;
        public fixed uint Predefined[1025];
        public fixed uint Current[1025];
    }

    private static uint VersionOf<T>() where T : unmanaged => (uint)sizeof(T) | 1u << 16;

    public string? Unavailable
    {
        get
        {
            lock (_gate) return Open() ? null : _problem;
        }
    }

    public LimitState Read(string executable) => InSession(session => Read(session, executable, out _));

    public void Write(string executable, int fps) => InSession(session =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fps);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fps, GpuLimitManager.Maximum);
        Read(session, executable, out var profile);
        if (profile == 0) profile = Create(session, executable);
        var setting = (Setting*)NativeMemory.AllocZeroed((nuint)sizeof(Setting));
        try
        {
            (setting->Version, setting->Id, setting->Type) = (VersionOf<Setting>(), FrameRateLimit, 0);
            setting->Current[0] = (uint)fps;
            Check(((delegate* unmanaged[Cdecl]<nint, nint, Setting*, int>)Function(0x577DD202))(session, profile, setting), "definir o limite");
        }
        finally
        {
            NativeMemory.Free(setting);
        }

        return Save(session);
    });

    public void Clear(string executable, bool removeProfile) => InSession(session =>
    {
        Read(session, executable, out var profile);
        if (profile == 0) return true;
        // Só um perfil com o nome do T9Boost é apagado: um que a pessoa ou o driver criou depois continua.
        if (removeProfile && NameOf(session, profile) == OwnProfile) Check(((delegate* unmanaged[Cdecl]<nint, nint, int>)Function(0x17093206))(session, profile), "remover o perfil");
        else
        {
            var status = ((delegate* unmanaged[Cdecl]<nint, nint, uint, int>)Function(0xE4A26362))(session, profile, FrameRateLimit);
            if (status == SettingNotFound) return true;
            Check(status, "retirar o limite");
        }

        return Save(session);
    });

    private LimitState Read(nint session, string executable, out nint profile)
    {
        profile = Find(session, executable);
        // Sem perfil próprio, vale o que estiver no perfil global em uso.
        var source = profile;
        if (source == 0) Check(((delegate* unmanaged[Cdecl]<nint, nint*, int>)Function(0x617BFF9F))(session, &source), "ler o perfil global");
        var setting = (Setting*)NativeMemory.AllocZeroed((nuint)sizeof(Setting));
        try
        {
            setting->Version = VersionOf<Setting>();
            var status = ((delegate* unmanaged[Cdecl]<nint, nint, uint, Setting*, int>)Function(0x73BF8338))(session, source, FrameRateLimit, setting);
            if (status == SettingNotFound) return new(profile == 0 ? null : NameOf(session, profile), null, 0);
            Check(status, "ler o limite");
            var value = (int)Math.Min(setting->Current[0], GpuLimitManager.Maximum);
            var own = profile != 0 && setting->Location == 0 && setting->IsCurrentPredefined == 0;
            return new(profile == 0 ? null : NameOf(session, profile), own ? value : null, value);
        }
        finally
        {
            NativeMemory.Free(setting);
        }
    }

    /// <summary>Com o caminho completo, o driver devolve o perfil que ele mesmo vai aplicar ao abrir o programa.</summary>
    private nint Find(nint session, string executable)
    {
        nint profile = 0;
        var application = (Application*)NativeMemory.AllocZeroed((nuint)sizeof(Application));
        var name = (char*)NativeMemory.AllocZeroed(2048 * sizeof(char));
        try
        {
            application->Version = VersionOf<Application>();
            Copy(executable.Replace('\\', '/'), name);
            var status = ((delegate* unmanaged[Cdecl]<nint, char*, nint*, Application*, int>)Function(0xEEE566B2))(session, name, &profile, application);
            if (status is NotFound or ProfileNotFound) return 0;
            Check(status, "procurar o perfil do jogo");
            return profile;
        }
        finally
        {
            NativeMemory.Free(name);
            NativeMemory.Free(application);
        }
    }

    private nint Create(nint session, string executable)
    {
        nint handle = 0;
        var profile = (Profile*)NativeMemory.AllocZeroed((nuint)sizeof(Profile));
        var application = (Application*)NativeMemory.AllocZeroed((nuint)sizeof(Application));
        try
        {
            profile->Version = VersionOf<Profile>();
            Copy(OwnProfile, profile->Name);
            Check(((delegate* unmanaged[Cdecl]<nint, Profile*, nint*, int>)Function(0xCC176068))(session, profile, &handle), "criar o perfil do jogo");
            application->Version = VersionOf<Application>();
            Copy(Path.GetFileName(executable).ToLowerInvariant(), application->Name);
            Copy("Counter-Strike 2", application->FriendlyName);
            Check(((delegate* unmanaged[Cdecl]<nint, nint, Application*, int>)Function(0x4347A9DE))(session, handle, application), "incluir o jogo no perfil");
            return handle;
        }
        finally
        {
            NativeMemory.Free(application);
            NativeMemory.Free(profile);
        }
    }

    private string NameOf(nint session, nint profile)
    {
        var info = (Profile*)NativeMemory.AllocZeroed((nuint)sizeof(Profile));
        try
        {
            info->Version = VersionOf<Profile>();
            Check(((delegate* unmanaged[Cdecl]<nint, nint, Profile*, int>)Function(0x61CD6FD6))(session, profile, info), "ler o perfil do jogo");
            return new string(info->Name, 0, new ReadOnlySpan<char>(info->Name, 2048).IndexOf('\0') is >= 0 and var end ? end : 2048);
        }
        finally
        {
            NativeMemory.Free(info);
        }
    }

    private static void Copy(string text, char* destination)
    {
        if (text.Length >= 2048) throw new LimiterException("O caminho do jogo é longo demais para o driver.");
        text.CopyTo(new Span<char>(destination, 2048));
    }

    private bool Save(nint session)
    {
        Check(((delegate* unmanaged[Cdecl]<nint, int>)Function(0xFCBC7E14))(session), "gravar");
        return true;
    }

    /// <summary>Cada operação lê o estado atual do driver: o Painel da NVIDIA pode ter gravado no intervalo.</summary>
    private T InSession<T>(Func<nint, T> work)
    {
        lock (_gate)
        {
            if (!Open()) throw new LimiterException(_problem!);
            nint session = 0;
            Check(((delegate* unmanaged[Cdecl]<nint*, int>)Function(0x0694D52E))(&session), "abrir as configurações");
            try
            {
                Check(((delegate* unmanaged[Cdecl]<nint, int>)Function(0x375DBD6B))(session), "ler as configurações");
                return work(session);
            }
            finally
            {
                _ = ((delegate* unmanaged[Cdecl]<nint, int>)Function(0xDAD9CFF8))(session);
            }
        }
    }

    /// <summary>
    /// A biblioteca fica carregada até o fim: a leitura dos sensores da placa usa a mesma, e encerrá-la aqui a derrubaria.
    /// </summary>
    private bool Open()
    {
        if (_opened) return _problem is null;
        _opened = true;
        if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"), out var library) || !NativeLibrary.TryGetExport(library, "nvapi_QueryInterface", out var query))
        {
            _problem = "Este recurso usa o limitador oficial do driver da NVIDIA, que não foi encontrado neste computador.";
            return false;
        }

        _query = (delegate* unmanaged[Cdecl]<uint, void*>)query;
        try
        {
            var status = ((delegate* unmanaged[Cdecl]<int>)Function(0x0150E828))();
            if (status != 0) _problem = status == NoDevice ? "O driver da NVIDIA está instalado, mas nenhuma placa dela está ativa." : $"O driver da NVIDIA não respondeu (código {status}). Atualize o driver de vídeo.";
        }
        catch (LimiterException e)
        {
            _problem = e.Message;
        }

        return _problem is null;
    }

    private void* Function(uint id)
    {
        var function = _query(id);
        return function != null ? function : throw new LimiterException("Este driver da NVIDIA não oferece o limitador de quadros. Atualize o driver de vídeo.");
    }

    private static void Check(int status, string step)
    {
        if (status == 0) return;
        throw new LimiterException(status == NeedsAdministrator ? "O driver da NVIDIA só aceita essa mudança com permissão de administrador, que o T9Boost não usa." : $"O driver da NVIDIA não conseguiu {step} (código {status}).");
    }
}
