using System.Runtime.InteropServices;

namespace Core;

/// <summary>
/// 调用平台外部程序：系统默认程序打开、指定程序打开、在文件管理器中定位。
/// 三个方法共享"调用外部程序"这一职责，平台分支各自封装在私有方法内。
/// </summary>
public partial class FileLauncher
{
    // ==================== 公开入口 ====================

    /// <summary>用系统默认关联程序打开文件。</summary>
    public static void OpenWithSystemDefaultApp(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("文件路径不能为空。", nameof(filePath));

        if (OperatingSystem.IsWindows())
            OpenDefaultOnWindows(filePath);
        else if (OperatingSystem.IsLinux())
            OpenDefaultOnLinux(filePath);
        else
            throw new PlatformNotSupportedException("当前平台不支持默认程序打开。");
    }

    /// <summary>用用户指定的外部程序打开文件（Windows/Linux 通用，无分支）。</summary>
    public static Process? OpenWithSpecifiedAppAndReturn(string appPath, string filePath)
    {
        if (string.IsNullOrWhiteSpace(appPath))
            throw new ArgumentException("程序路径不能为空。", nameof(appPath));
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("文件路径不能为空。", nameof(filePath));

        var psi = new ProcessStartInfo
        {
            FileName = appPath,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(filePath);
        return Process.Start(psi);
    }

    /// <summary>在系统文件管理器中定位并选中文件/文件夹。</summary>
    public static void LocateInFileManager(string filePath)
    {
        if (!File.Exists(filePath) && !Directory.Exists(filePath))
            return;

        if (OperatingSystem.IsWindows())
            LocateOnWindows(filePath);
        else if (OperatingSystem.IsLinux())
            LocateOnLinux(filePath);
        // 其他平台可按需扩展
    }

    // ==================== 需求一：默认程序 ====================

    private static void OpenDefaultOnWindows(string filePath)
    {
        Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
    }

    private static void OpenDefaultOnLinux(string filePath)
    {
        var psi = new ProcessStartInfo("xdg-open")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(filePath);
        Process.Start(psi);
    }

    // ==================== 需求三：文件管理器定位 ====================

    private static void LocateOnWindows(string filePath)
    {
        // 文件夹：打开父目录并选中它（或用 explorer 直接打开，看你想要哪种语义）
        if (Directory.Exists(filePath))
        {
            Process.Start("explorer.exe", $"/select,\"{filePath}\"");
            return;
        }

        // 文件：用 Shell32 打开父目录并选中文件
        IntPtr pidlList = ILCreateFromPathW(filePath);
        if (pidlList == IntPtr.Zero) return;

        try
        {
            Marshal.ThrowExceptionForHR(
                SHOpenFolderAndSelectItems(pidlList, 0, IntPtr.Zero, 0));
        }
        finally
        {
            ILFree(pidlList);
        }
    }

    private static void LocateOnLinux(string filePath)
    {
        // 首选 D-Bus：让真正的文件管理器定位并选中目标（文件、目录都支持）。
        // 不优先用 xdg-open —— 它会把目标交给"默认关联程序"打开：
        // 本机 inode/directory 的默认程序被设成了 PeaZip，于是"在资源浏览器中打开"变成了打开 PeaZip。
        if (TryShowViaDbus(filePath))
            return;

        // D-Bus 不可用时，直接调用常见文件管理器（带 --select 选中目标）。
        if (TryLocateWithKnownFileManagers(filePath))
            return;

        // 最后的兜底：打开目标所在目录。
        string? dir = Directory.Exists(filePath) ? filePath : Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && TryLocateWithKnownFileManagers(dir))
            return;

        // 实在没有可用文件管理器时，才回退到原来的 xdg-open 实现（见 LocateOnLinuxViaXdgOpen）。
        LocateOnLinuxViaXdgOpen(filePath);
    }

    // ==================== 保留：原 xdg-open 定位实现（勿删） ====================
    // 这是修复前 LocateOnLinux 的原样实现，按要求保留。
    // 不把它作为主路径的原因：xdg-open 是"用默认关联程序打开"，不是"用文件管理器定位"。
    // 若系统里 inode/directory 的默认程序是 PeaZip 之类的压缩软件，
    // xdg-open <目录> 会直接打开 PeaZip，而不是 Dolphin —— 这正是本次 bug 的根因。
    // 现仅作为所有现代方案都不可用时的最后兜底。
    private static void LocateOnLinuxViaXdgOpen(string filePath)
    {
        if (Directory.Exists(filePath))
        {
            Process.Start("xdg-open", filePath);
            return;
        }

        if (TryShowViaDbus(filePath))
            return;

        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Process.Start("xdg-open", dir);
    }

    private static bool TryLocateWithKnownFileManagers(string path)
    {
        // 支持 --select 的文件管理器：打开所在目录并选中目标。
        foreach (var (cmd, selectFlag) in new[]
                 {
                     ("dolphin", "--select"),
                     ("nautilus", "--select"),
                     ("nemo", "--select"),
                     ("caja", "--select"),
                 })
        {
            if (TryStart(cmd, selectFlag, path))
                return true;
        }

        // 不支持 --select 的文件管理器：退而求其次，打开所在目录。
        string? dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (dir is null)
            return false;

        foreach (var cmd in new[] { "dolphin", "nautilus", "nemo", "caja", "thunar", "pcmanfm" })
        {
            if (TryStart(cmd, dir))
                return true;
        }

        return false;
    }

    private static bool TryStart(string command, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(command)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            Process.Start(psi);
            return true;
        }
        catch
        {
            // 命令未安装时 Process.Start 会抛 Win32Exception，这里当作"不可用"处理。
            return false;
        }
    }

    private static bool TryShowViaDbus(string filePath)
    {
        try
        {
            var psi = new ProcessStartInfo("dbus-send")
            {
                UseShellExecute = false,
                RedirectStandardError = true
            };
            foreach (var arg in new[]
                     {
                         "--session", "--print-reply",
                         "--dest=org.freedesktop.FileManager1",
                         "/org/freedesktop/FileManager1",
                         "org.freedesktop.FileManager1.ShowItems",
                         $"array:string:{ToFileUri(filePath)}", "string:"
                     })
                psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi);
            return proc != null && proc.WaitForExit(3000) && proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把本地绝对路径转成 file:// URI，正确处理空格、中文、#、% 等字符。</summary>
    private static string ToFileUri(string path)
    {
        return new UriBuilder { Scheme = "file", Host = "", Path = Path.GetFullPath(path) }.Uri.AbsoluteUri;
    }

    // ==================== Windows P/Invoke ====================

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(IntPtr pidlList);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr ILCreateFromPathW(string pszPath);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(
        IntPtr pidlList, uint cild, IntPtr children, uint dwFlags);
}