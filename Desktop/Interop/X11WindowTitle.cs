using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Desktop.Interop;

/// <summary>
/// 修复 Linux（X11，含 Wayland 会话下的 XWayland）上中文字窗口标题乱码。
///
/// 现象：Windows(Skia/Win32 头) 正常，Linux 上标题显示成 "æœ¬å­ç®¡ç†å™¨" 这种乱码。
///
/// 原因（Uno 6.7 实测，反编译 Uno.UI.Runtime.Skia.X11.X11WindowWrapper 得到）：
///   set => XLib.XStoreName(display, window, value);
///     - XStoreName 写的是 legacy 的 WM_NAME 属性，X11 规定该属性类型为 STRING，
///       即单字节 latin-1。托管字符串过去时是 UTF-8 字节（Unix 上 DllImport 的默认
///       ANSI 就是 UTF-8），于是 UTF-8 字节被当成 latin-1 显示 → 乱码。
///     - 而且它从不设置 EWMH 的 _NET_WM_NAME（UTF8_STRING）。按 free-desktop 规范，
///       窗口管理器只有在 _NET_WM_NAME 存在时才优先用它，否则回退读 WM_NAME；
///       既然没有 _NET_WM_NAME，KWin / mutter / xfwm 就只能读那个 latin-1 的 WM_NAME。
///   Windows 上不存在这个问题，因为 Win32 的窗口标题是 UTF-16（SetWindowTextW）。
///
/// 修法（与 GTK 的做法一致）：在 Uno 写完标题之后，我们自己往同一个 X 窗口上补一份
/// 类型为 UTF8_STRING 的 _NET_WM_NAME。窗口管理器会优先采用它。
/// WM_NAME 保持不动：它本来就只能是 latin-1，中文无法无损表示，规范也是建议客户端
/// 在不可转换时干脆不设。
///
/// 说明：
///   - 只有 Linux 才执行，Windows / 其它 TFM 直接返回（Windows 的标题本来就正常）。
///   - X 窗口 id 通过 Uno 的公开 API Uno.UI.Xaml.WindowHelper.GetNativeWindow(window)
///     拿到 X11NativeWindow.WindowId；这里用反射访问，是为了让同一个文件在
///     net10.0-desktop 与 net10.0-windows10.0.26100 两个 TFM 下都能编译
///     （Uno.UI.dll 只在 Skia 头存在，写死类型名会让 Windows 头编译不过）。
///   - 自己开一条 X 连接（XOpenDisplay(null)）去改属性：X 属性存在服务端，
///     任何持有窗口 id 的客户端都能改，不需要借用 Uno 内部的 Display 指针和它的 XLock。
/// </summary>
internal static class X11WindowTitle
{
    private const string LibX11 = "libX11.so.6";

    /// <summary>
    /// 把 <paramref name="title"/> 以 UTF-8 写进窗口的 _NET_WM_NAME。
    /// 建议在 window.Activate() 之前调用一次（窗口管理器在 map 时就会读取），
    /// 之后再调用一次兜底（应对个别 WM 在 map 时缓存了标题）。
    /// 失败时静默返回：最坏情况就是回到原来的乱码，不影响程序运行。
    /// </summary>
    public static void Apply(Microsoft.UI.Xaml.Window window, string? title)
    {
        // 只有 Linux 需要（Windows 头走 UTF-16 标题，不需要也不应该走这条路）
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(title))
        {
            return;
        }

        try
        {
            var xid = GetX11WindowId(window);
            if (xid == 0)
            {
                return;
            }

            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero)
            {
                return;
            }

            try
            {
                var atomUtf8String = XInternAtom(display, "UTF8_STRING", onlyIfExists: false);
                var atomNetWmName = XInternAtom(display, "_NET_WM_NAME", onlyIfExists: false);

                var bytes = System.Text.Encoding.UTF8.GetBytes(title);

                // format=8（按字节）、mode=0（PropModeReplace）
                XChangeProperty(
                    display,
                    xid,
                    atomNetWmName,
                    atomUtf8String,
                    8,
                    0,
                    bytes,
                    bytes.Length);

                XFlush(display);
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (Exception e)
        {
            // 用 DllNotFoundException / EntryPointNotFoundException 兜住没有 libX11 的环境
            System.Diagnostics.Debug.WriteLine($"[X11WindowTitle] 设置 UTF-8 标题失败: {e}");
        }
    }

    private static MethodInfo? _getNativeWindow;

    /// <summary> 取 Uno 的 X11 原生窗口 id（XID），拿不到就返回 0 </summary>
    private static nint GetX11WindowId(Microsoft.UI.Xaml.Window window)
    {
        _getNativeWindow ??= Type.GetType("Uno.UI.Xaml.WindowHelper, Uno.UI")
            ?.GetMethod("GetNativeWindow", BindingFlags.Public | BindingFlags.Static);

        var native = _getNativeWindow?.Invoke(null, [window]);
        if (native is null)
        {
            return 0;
        }

        // Uno.UI.NativeElementHosting.X11NativeWindow（public sealed，属性 public nint WindowId）
        var windowId = native.GetType()
            .GetProperty("WindowId", BindingFlags.Public | BindingFlags.Instance)
            ?.GetValue(native);

        return windowId is nint n ? n : 0;
    }

    [DllImport(LibX11)]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport(LibX11)]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport(LibX11)]
    private static extern IntPtr XInternAtom(
        IntPtr display,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string atomName,
        [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [DllImport(LibX11)]
    private static extern int XChangeProperty(
        IntPtr display,
        IntPtr window,
        IntPtr property,
        IntPtr type,
        int format,
        int mode,
        byte[] data,
        int nelements);

    [DllImport(LibX11)]
    private static extern int XFlush(IntPtr display);
}
