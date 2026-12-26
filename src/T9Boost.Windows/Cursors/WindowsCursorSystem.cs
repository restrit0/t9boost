using System.Runtime.InteropServices;
using Microsoft.Win32;
using T9Boost.Core.Cursors;

namespace T9Boost.Windows.Cursors;

/// <summary>
/// O ponteiro do usuário atual, pelos valores que o Painel de Controle e as Configurações gravam. Só o registro do próprio usuário é
/// alterado: não pede administrador e não toca nos arquivos do Windows.
/// </summary>
public sealed partial class WindowsCursorSystem : ICursorSystem
{
    private const string Cursors = @"Control Panel\Cursors", Accessibility = @"Software\Microsoft\Accessibility";
    private const uint SetCursors = 0x0057, SetCursorSize = 0x2029, Save = 1, Announce = 2;

    public CursorState Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Cursors);
        using var accessibility = Registry.CurrentUser.OpenSubKey(Accessibility);
        var files = new Dictionary<CursorRole, CursorValue>();
        foreach (var role in CursorRoles.All)
            if (key?.GetValue(role.ToString(), null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text) files[role] = new(text, key.GetValueKind(role.ToString()) == RegistryValueKind.ExpandString);
        return new(files, key?.GetValue(null) as string, key?.GetValue("Scheme Source") as int?, key?.GetValue("CursorBaseSize") as int?, accessibility?.GetValue("CursorSize") as int?);
    }

    public void Write(CursorState state)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Cursors);
            foreach (var role in CursorRoles.All)
                Put(key, role.ToString(), state.Files.GetValueOrDefault(role)?.Text, state.Files.GetValueOrDefault(role)?.Expand == false ? RegistryValueKind.String : RegistryValueKind.ExpandString);
            Put(key, "", state.Scheme, RegistryValueKind.String);
            Put(key, "Scheme Source", state.Source, RegistryValueKind.DWord);
            Put(key, "CursorBaseSize", state.Pixels, RegistryValueKind.DWord);
            using var accessibility = Registry.CurrentUser.CreateSubKey(Accessibility);
            Put(accessibility, "CursorSize", state.Size, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new InvalidOperationException("O Windows não deixou alterar o ponteiro neste usuário.", e);
        }

        static void Put(RegistryKey key, string name, object? value, RegistryValueKind kind)
        {
            if (value is null) key.DeleteValue(name, throwOnMissingValue: false);
            else key.SetValue(name, value, kind);
        }
    }

    public bool Reload(int pixels)
    {
        if (!Resize(pixels)) Core.Common.LocalLog.Info("O Windows não aceitou o tamanho do ponteiro agora. Ele vale a partir da próxima entrada no Windows.");
        return SystemParametersInfo(SetCursors, 0, 0, Announce) != 0;
    }

    /// <summary>
    /// O tamanho não tem chamada documentada. Esta é a que o aplicativo Configurações usa; se um Windows futuro a recusar, o registro já está
    /// gravado e o tamanho vale a partir da próxima entrada.
    /// </summary>
    public static bool Resize(int pixels) => SystemParametersInfo(SetCursorSize, 0, pixels, Save | Announce) != 0;

    public bool CanLoad(string file) => Load(file, 32) is { IsInvalid: false } cursor && Release(cursor);
    public bool Exists(string file) => File.Exists(file);

    /// <summary>O que o Windows informa sobre o ponteiro, para o autoteste entender um tamanho que não mudou.</summary>
    public static string Describe()
    {
        var info = new PointerInfo { Size = Marshal.SizeOf<PointerInfo>() };
        var read = GetCursorInfo(ref info) != 0;
        return $"LoadCursor {CurrentPixels()}, em uso {(read && info.Cursor != 0 ? PixelsOf(info.Cursor) : null)}, estado {(read ? info.Flags : -1)}, mouse presente {GetSystemMetrics(19)}, SM_CXCURSOR {GetSystemMetrics(13)}";
    }

    /// <summary>Lado do ponteiro que o Windows está usando agora, em pixels da tela.</summary>
    public static int? CurrentPixels()
    {
        var arrow = LoadCursor(0, 32512);
        return arrow == 0 ? null : PixelsOf(arrow);
    }

    private static int? PixelsOf(nint cursor)
    {
        if (!GetIconInfo(cursor, out var info)) return null;
        try
        {
            return GetObject(info.Color != 0 ? info.Color : info.Mask, Marshal.SizeOf<Bitmap>(), out var bitmap) != 0 ? bitmap.Width : null;
        }
        finally
        {
            if (info.Color != 0) DeleteObject(info.Color);
            if (info.Mask != 0) DeleteObject(info.Mask);
        }
    }

    public static int Scaled(int pixels) => (int)Math.Round(pixels * GetDpiForSystem() / 96.0);

    /// <summary>Um cursor aberto para prévia. Quem recebe libera.</summary>
    public static CursorHandle Load(string file, int size) => new(LoadImage(0, file, 2, size, size, 0x10));

    private static bool Release(CursorHandle cursor)
    {
        cursor.Dispose();
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon, HotX, HotY;
        public nint Mask, Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, Stride;
        public ushort Planes, Bits;
        public nint Pixels;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public int Size, Flags;
        public nint Cursor;
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorInfo(ref PointerInfo info);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static partial int SystemParametersInfo(uint action, uint parameter, nint value, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadImage(nint module, string name, uint type, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static partial nint LoadCursor(nint module, nint name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static partial int GetObject(nint handle, int size, out Bitmap bitmap);

    [LibraryImport("gdi32.dll")]
    private static partial int DeleteObject(nint handle);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();
}

public sealed partial class CursorHandle : SafeHandle
{
    internal CursorHandle(nint handle) : base(0, ownsHandle: true) => SetHandle(handle);

    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle() => DestroyCursor(handle) != 0;

    [LibraryImport("user32.dll")]
    private static partial int DestroyCursor(nint cursor);
}
