using System.Runtime.InteropServices;

namespace FontManager.Core.Services;

/// <summary>
/// P/Invoke-declaraties voor het (de)registreren van fonts bij Windows.
/// </summary>
internal static partial class NativeMethods
{
    public const int HWND_BROADCAST = 0xffff;
    public const uint WM_FONTCHANGE = 0x001D;
    public const uint SMTO_ABORTIFHUNG = 0x0002;

    [LibraryImport("gdi32.dll", EntryPoint = "AddFontResourceW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int AddFontResource(string fileName);

    [LibraryImport("gdi32.dll", EntryPoint = "RemoveFontResourceW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveFontResource(string fileName);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    public static partial IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out UIntPtr result);
}
