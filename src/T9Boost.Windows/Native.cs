using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace T9Boost.Windows;

/// <summary>Assinaturas da API do Windows. Somente funções documentadas pela Microsoft.</summary>
internal static unsafe partial class Native
{
    internal const uint FileFlagBackupSemantics = 0x02000000;
    internal const uint FileFlagOpenReparsePoint = 0x00200000;
    internal const int ThreadModeBackgroundBegin = 0x00010000;
    internal const int ThreadModeBackgroundEnd = 0x00020000;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    internal static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* path, uint length, uint flags);

    // FILETIME tem alinhamento de 4 bytes; usar long exigiria Pack = 4.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct FileInformation
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetVolumePathName(string file, char* volume, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct FindStreamData
    {
        public long Size;
        public fixed char Name[296];
    }

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstStreamW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindFirstStream(string file, int level, out FindStreamData data, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "FindNextStreamW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FindNextStream(nint handle, out FindStreamData data);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool FindClose(nint handle);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentThread();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetThreadPriority(nint thread, int priority);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPerformanceInfo(ref PerformanceInformation information, uint size);

    [LibraryImport("ntdll.dll")]
    internal static partial int NtQuerySystemInformation(int kind, byte* buffer, uint length, out uint needed);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* name, ref uint length);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerStatus
    {
        public byte AcLine, BatteryFlag, BatteryPercent, SaverActive;
        public int BatteryLife, BatteryFullLife;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemPowerStatus(out PowerStatus status);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerGetActiveScheme(nint root, out nint scheme);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerReadFriendlyName(nint root, in Guid scheme, nint subgroup, nint setting, char* buffer, ref uint size);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerSetActiveScheme(nint root, in Guid scheme);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerDuplicateScheme(nint root, in Guid source, ref Guid* destination);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerDeleteScheme(nint root, in Guid scheme);

    [LibraryImport("powrprof.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PowerWriteFriendlyName(nint root, in Guid scheme, nint subgroup, nint setting, string name, uint size);

    [LibraryImport("powrprof.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PowerWriteDescription(nint root, in Guid scheme, nint subgroup, nint setting, string text, uint size);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerWriteDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerEnumerate(nint root, nint scheme, nint subgroup, uint access, uint index, byte* buffer, ref uint size);

    [LibraryImport("kernel32.dll")]
    internal static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nuint SetThreadAffinityMask(nint thread, nuint mask);

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW")]
    internal static partial uint PdhOpenQuery(nint source, nint user, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out PdhValue value);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCloseQuery(nint query);

    [StructLayout(LayoutKind.Explicit)]
    internal struct PdhValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Double;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RecycleBinInfo
    {
        public uint Size;
        public long Bytes, Items;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW")]
    internal static partial int SHQueryRecycleBin(nint root, ref RecycleBinInfo info);

    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW")]
    internal static partial int SHEmptyRecycleBin(nint window, nint root, uint flags);

    [LibraryImport("shell32.dll")]
    internal static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("shell32.dll")]
    internal static partial int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DisplayDevice
    {
        public uint Size;
        public fixed char Name[32];
        public fixed char Description[128];
        public uint Flags;
        public fixed char Id[128];
        public fixed char Key[128];
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint window);

    [LibraryImport("iphlpapi.dll")]
    public static partial uint GetBestInterface(uint address, out uint index);

    [LibraryImport("user32.dll")]
    public static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice data, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceMode
    {
        public fixed char DeviceName[32];
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TrueType, Collate;
        public fixed char FormName[32];
        public ushort LogPixels;
        public uint BitsPerPixel, Width, Height, DisplayFlags, Frequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumDisplaySettings(string device, uint mode, ref DeviceMode data);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint id);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetProcessId(SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint id);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputLength, void* output, uint outputLength, out uint returned, nint overlapped);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    internal static string Text(char* start) => new(start);

    /// <summary>Prefixo de caminho estendido, necessário acima de 260 caracteres.</summary>
    internal static string Extended(string path) => path.Length < 248 || path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SuspendResumeParameters
    {
        public delegate* unmanaged[Stdcall]<nint, uint, nint, uint> Callback;
        public nint Context;
    }

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerRegisterSuspendResumeNotification(uint flags, SuspendResumeParameters* recipient, out nint registration);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerUnregisterSuspendResumeNotification(nint registration);
}
