using System.Runtime.InteropServices;

namespace ZhiTi.Platform;

/// <summary>
/// 基于 .NET 10 源生成 [LibraryImport] 的 Win32 互操作声明（兼容 Native AOT，无运行时封送开销）。
/// </summary>
public static partial class NativeMethods
{
    /// <summary>仅限当前进程私有的 GDI 字体加载标志。</summary>
    public const uint FR_PRIVATE = 0x10;
    /// <summary>通知顶层窗口系统字体集合已变更的消息。</summary>
    public const uint WM_FONTCHANGE = 0x001D;
    /// <summary>若目标窗口已挂起则立即跳过，避免广播卡死主线程。</summary>
    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public static readonly nint HWND_BROADCAST = 0xFFFF;
    /// <summary>当字体文件被占用时，安排系统在下次重启后删除。</summary>
    public const uint MOVEFILE_DELAY_UNTIL_REBOOT = 0x00000004;
    /// <summary>限制 DLL 搜索路径为 System32，防止 DLL 劫持。</summary>
    public const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

    [LibraryImport("gdi32.dll", EntryPoint = "AddFontResourceExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial int AddFontResourceEx(string name, uint fl, nint reserved);

    [LibraryImport("gdi32.dll", EntryPoint = "RemoveFontResourceExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveFontResourceEx(string name, uint fl, nint reserved);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    public static partial nint SendMessageTimeout(
        nint hWnd,
        uint msg,
        nint wParam,
        nint lParam,
        uint flags,
        uint timeoutMs,
        out nint result);

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool MoveFileEx(string existingFileName, string? newFileName, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "SetDefaultDllDirectories", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetDefaultDllDirectories(uint directoryFlags);

    public static void BroadcastFontChange()
    {
        _ = SendMessageTimeout(HWND_BROADCAST, WM_FONTCHANGE, 0, 0, SMTO_ABORTIFHUNG, 1000, out _);
    }
}
