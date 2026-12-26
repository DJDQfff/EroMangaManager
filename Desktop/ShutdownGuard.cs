using System.Threading;
using Microsoft.UI.Windowing;
using Windows.ApplicationModel.Core;

namespace Desktop;

/// <summary>
/// 保证「关闭窗口 → 进程一定结束」。
///
/// 背景：Uno 6.7 的 Skia/X11 头里，主线程跑的是
/// <c>X11ApplicationHost.RunLoop()</c>（每 100ms 检查一次 <c>ShouldExit()</c>）。
/// 而 <c>ShouldExit()</c> 只有当 <c>DispatcherShutdownMode == OnLastWindowClose</c>
/// 且 <c>X11XamlRootHost.AllWindowsDone()</c> 为 true 时才成立，后者又依赖
/// <c>_x11WindowToXamlRootHost</c> 这张窗口注册表被清空。
/// 实测：点关闭按钮后 X 窗口确实销毁了，但注册表里仍残留一条映射，
/// <c>ShouldExit()</c> 永远为 false，主循环一直空转，进程不退出（内置服务也就一直占着端口）。
///
/// 这里用三层冗余保证退出：
/// 1) <see cref="AppWindow.Closing"/>：WM 发来关闭请求时（窗口销毁之前）先布兜底；
/// 2) <see cref="Window.Closed"/>：托管窗口已关闭，先优雅停止内置服务（见 <see cref="SetCleanup"/>），
///    再主动请求 Uno 退出（置位 ExitRequested 并关闭所有窗口，走完注销链路）；
/// 3) 兜底线程：不依赖 UI 线程与主循环（主循环此刻可能正卡在 Thread.Sleep 里），
///    宽限时间到后用 <see cref="Environment.Exit"/> 结束进程；万一终结器卡住再补一刀 Kill。
/// </summary>
internal static class ShutdownGuard
{
    /// <summary>清理（内置服务优雅停止）最长等待时间；超过就继续退出，避免关窗后卡住</summary>
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(4);

    /// <summary>兜底是否已启动：1 = 已启动，保证只启动一次</summary>
    private static int _armed;

    /// <summary>退出前要做的清理（优雅停止内置服务），由 App 在启动时注入</summary>
    private static Func<Task>? _cleanup;

    /// <summary>
    /// 注册退出前的清理动作。在关窗流程里先 await 它（带超时），
    /// 再请求 Uno 退出，保证 Kestrel 正常收尾、端口由服务自己释放。
    /// </summary>
    public static void SetCleanup(Func<Task> cleanup) => _cleanup = cleanup;

    public static void Attach(Window window)
    {
        // 第一层：关闭请求刚到达时先布兜底，避免后续链路不干净时无人收尾
        try
        {
            window.AppWindow.Closing += OnClosing;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[ShutdownGuard] 订阅 AppWindow.Closing 失败：{e.Message}");
        }

        // 第二层：托管窗口已关闭（此时 Uno 自己的关闭流程已开始），主动请求退出
        window.Closed += OnClosed;
    }

    private static void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // 不取消用户关闭；只布兜底（留足优雅停止 + Uno 退出的时间）
        Arm("AppWindow.Closing", graceMs: 8000);
    }

    private static void OnClosed(object sender, WindowEventArgs args)
    {
        Arm("Window.Closed", graceMs: 6000);

        // 放到线程池执行：避免在关闭回调里重入 Uno 的关闭流程，
        // 也避免挡住在关闭过程中可能仍需排空的 UI 线程。
        _ = Task.Run(ShutdownAsync);
    }

    /// <summary>
    /// 先优雅停止内置服务（Kestrel 收尾、端口自己释放），再请求 Uno 退出。
    /// 两步都有超时：任何一步卡住，等待中的兜底线程都会把进程结束掉。
    /// </summary>
    private static async Task ShutdownAsync()
    {
        var cleanup = _cleanup;
        if (cleanup is not null)
        {
            try
            {
                await cleanup().WaitAsync(CleanupTimeout);
            }
            catch (Exception e)
            {
                // 包括 TimeoutException：服务没停干净也继续退出，端口随进程结束释放
                Debug.WriteLine($"[ShutdownGuard] 停止内置服务失败/超时：{e.Message}");
            }
        }

        // 主动请求 Uno 退出：X11 头上会走到 X11CoreApplicationExtension.Exit()，
        // 置位 ExitRequested（ShouldExit() 立即为 true）并 CloseAllWindows() 把窗口
        // 注册表清空。
        try
        {
            CoreApplication.Exit();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[ShutdownGuard] CoreApplication.Exit 失败：{e.Message}");
        }
    }

    private static void Arm(string source, int graceMs)
    {
        if (Interlocked.Exchange(ref _armed, 1) == 1)
            return;

        Debug.WriteLine($"[ShutdownGuard] {source} 触发，{graceMs}ms 后兜底结束进程");

        // 独立线程：Uno 主线程（RunLoop）可能正卡在 Thread.Sleep，任何依赖
        // UI 线程 / DispatcherQueue 的退出方式都不可靠。
        new Thread(() => ForceExit(graceMs))
        {
            IsBackground = true,
            Name = "ShutdownGuard",
        }.Start();
    }

    private static void ForceExit(int graceMs)
    {
        Thread.Sleep(graceMs);

        // Environment.Exit 会在调用线程上跑终结器；万一被卡住，用第二个线程再补一刀
        new Thread(() =>
        {
            Thread.Sleep(2500);
            try
            {
                Process.GetCurrentProcess().Kill();
            }
            catch
            {
                // 进程已退出
            }
        })
        {
            IsBackground = true,
            Name = "ShutdownGuard.Kill",
        }.Start();

        try
        {
            Environment.Exit(0);
        }
        catch
        {
            // ignore
        }

        // Environment.Exit 理论上不返回；若真的返回/抛异常，直接硬杀
        try
        {
            Process.GetCurrentProcess().Kill();
        }
        catch
        {
            // ignore
        }
    }
}
