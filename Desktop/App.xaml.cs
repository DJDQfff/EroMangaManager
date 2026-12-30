// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

using Desktop.Interop;
using Desktop.Views;

namespace Desktop;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary> 根窗口（OnLaunched 里创建，DI 里注入的 Window 也指向它） </summary>
    public static Window? RootWindow { get; private set; }

#if DEBUG
    /// <summary>
    /// Debug 构建的测试漫画目录：只在启动扫描和书架默认选中时使用，
    /// 不登记进数据库，也不写入 AppConfig.ini。
    /// </summary>
    public static string TestMangaFolder { get; } =
        OperatingSystem.IsWindows() ? "D:/test" : "/mnt/Storage/test";
#endif

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();

        // Linux(X11) 上 Uno 的 Application.DispatcherShutdownMode 默认是 OnExplicitShutdown，
        // 而 X11 宿主的退出判断（X11ApplicationHost.ShouldExit）只在 OnLastWindowClose 时
        // 检查“所有窗口是否已关闭”。默认值下点击标题栏关闭按钮只会销毁窗口，主循环继续运行，
        // 系统监视器里仍能看到进程。改成 OnLastWindowClose，关闭最后一个窗口即退出程序。
        DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
    }

    private void ConfigureServices(LaunchActivatedEventArgs args)
    {
        var appBuilder = this.CreateBuilder(args)
            .Configure(host =>
            {
                host.UseLocalization()
                    .ConfigureServices(
                        (context, services) =>
                        {
                            //services.AddSingleton<SimpleService>();
                            services.AddSingleton<IPages, Pages>();
                            //无其他依赖项
                            services.AddSingleton<ASPNETCoreServer>();
                            services.AddTransient<ClipboardHelper>();
                            services.AddTransient<ZipEntryHelper>();
                            services.AddTransient<MangaStreamProvider>();
                            services.AddTransient<Exporter>();
                            services.AddTransient<MangaIO_WinAppSDK>();
                            services.AddTransient<MangaIO_Linux>();
                            services.AddTransient<MangaIO>(sp =>
                                OperatingSystem.IsLinux()
                                    ? sp.GetRequiredService<MangaIO_Linux>()
                                    : sp.GetRequiredService<MangaIO_WinAppSDK>()
                            );
                            services.AddSingleton<CoverSetter>();
                            services.AddSingleton<ObservableCollectionVM>();
                            services.AddTransient<ISettingFilePath, WinUISetting>();
                            services.AddTransient<StorageFolderHelper>();
                            //依赖前面的
                            services.AddTransient<Translator>();
                            services.AddSingleton<CoverHelper>();
                            services.AddSingleton<UnoLibrary.MainShell>();
                            // Window 由 OnLaunched 创建后赋给 RootWindow，这里用工厂取同一个实例
                            services.AddSingleton<Window>(sp => RootWindow!);
                            services.AddSingleton<MangaFactory>();
                            services.AddSingleton<SettingViewModel>();
                            services.AddTransient<TagCategorySelect>();
                            services.AddSingleton<ManageTagsViewModel2>();
                            services.AddTransient<ContentDialogCreater>();
                            //Pages
                            services.AddSingleton<MainPage>();
                            services.AddTransient<CommonSettingPage>();
                            services.AddTransient<SettingPage>();
                            services.AddSingleton<Bookcase>();
                            services.AddTransient<UsageDocumentPage>();
                            services.AddTransient<UpdateRecordsPage>();
                            services.AddTransient<LibraryPage>();
                            services.AddTransient<GlobalSearchPage>();
                            services.AddTransient<TagsManagePage>();
                            services.AddTransient<FindSameManga>();
                            services.AddTransient<FindSameMangaPage2>();
                            services.AddTransient<IrregularNameSearch>();
                            services.AddSingleton<ServerPage>();
#if WINDOWS
                            services.AddSingleton<INotifier, Notifier_WinAppSDK>();
#else
                            services.AddSingleton<INotifier, Notifier_Linux>();
#endif
                            services.AddSingleton<MangaOperationViewModel>();
                            //services.AddTransient<SearchMangaViewModel>();
                            services.AddSingleton<SearchFilterViewModelFactory>();
                            //数据库
                            services.AddDbContextFactory<DataBase_Version3>(options =>
                                options.UseSqlite(
                                    $"Data Source={ApplicationData.Current.LocalFolder.Path}/localdatabase.db"
                                )
                            );
                            services.AddTransient<DatabaseController>();
                        }
                    );
            });

        Services = appBuilder.Build().Services;
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        ConfigureServices(args);
        //DatabaseConfig.ConnectingString = $"Data Source={ApplicationData.Current.LocalFolder.Path}\\localdatabase.db";
        //DatabaseController.Migrate();
        Services.GetRequiredService<DatabaseController>().Migrate();
        //using (var scope = Services.CreateScope())
        //{
        //    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<DataBase_Version3>>();
        //    using var context = factory.CreateDbContext();
        //    context.Database.Migrate(); // 在这里安全地执行迁移
        //}

        var language = Services
            .GetRequiredService<SettingViewModel>()
            .AppConfig.General.LanguageIndex switch
        {
            1 => "en",
            _ => "zh-CN", // 必须是 BCP-47（带连字符），且与 Strings\zh-CN 文件夹名一致
        };

        // 切换界面语言。以下结论均已实测/编译器验证，别再走回头路：
        // - CultureInfo（CurrentUICulture / DefaultThreadCurrentUICulture）→ Uno 头实测无效；
        // - ResourceContext.SetGlobalQualifierValue → Uno 上未实现（Uno0001，运行时不可用）；
        // - Microsoft.Windows.ApplicationModel.Resources.ResourceManager → 同样未实现（Uno0001）；
        // - ApplicationLanguages.PrimaryLanguageOverride → Uno 头已验证生效。
        // 时机要求：必须在创建任何窗口/页面、以及第一次调用 ResourceLoader.GetString 之前执行。
        // 这是旧的 WinUI/WinAppSDK 里 ResourceContext.SetGlobalQualifierValue 的替代方案，Uno 头不支持 SetGlobalQualifierValue。
        // Windows.ApplicationModel.Resources.Core.ResourceContext.SetGlobalQualifierValue(
        //     "Language",
        //     language
        // );
        Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;

        // 这是winapp上用的启动时确保运行时安装的，uno不清楚
        // DeploymentResult result = DeploymentManager.GetStatus();
        // if (result.Status is not DeploymentStatus.Ok)
        // {
        //     await Task.Run(() => DeploymentManager.Initialize());
        // }

        // If this is the first instance launched, then register it as the "main" instance.
        // If this isn't the first instance launched, then "main" will already be registered,
        // so retrieve it.
        //var mainInstance = Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey("main");

        // If the instance that'message executing the OnLaunched handler right now
        // isn't the "main" instance.
        // if (!mainInstance.IsCurrent)
        // {
        //     // Redirect the activation (and args) to the "main" instance, and exit.
        //     var activatedEventArgs = Microsoft
        //         .Windows.AppLifecycle.AppInstance.GetCurrent()
        //         .GetActivatedEventArgs();
        //     await mainInstance.RedirectActivationToAsync(activatedEventArgs);
        //     Process.GetCurrentProcess().Kill();
        //     return;
        // }

        // 共享主界面（UnoLibrary.MainWindow）+ Desktop 自己的窗口
        var shell = Services.GetRequiredService<MainShell>();
        var title = StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.AppDisplayName));
        var window = new Window { Title = title };
        #region 一个bug
        // ══════════════════════════════════════════════════════════════════════════
        // 【重要：不要删除此段注释，也不要删除下面这两行被注释掉的错误代码】
        // 它们记录的是 Uno 6.7 Skia 桌面头一个已实测确认的坐标 bug（不是历史遗留的
        // 无用代码）。删掉注释后，后来的人只会看到两行"莫名其妙被注释掉的标题栏代码"，
        // 很可能顺手恢复，从而重新引入整个 UI 的点击错位。
        // 只有在满足文末「五、恢复条件」的实测验证后，才可以动这两行。
        // ══════════════════════════════════════════════════════════════════════════
        //
        // ── 一、这两行原本是干什么的 ─────────────────────────────────────────────
        // 在 WinUI / WinAppSDK 里做「无边框 + 自绘标题栏」的标准两步：
        //
        //   window.ExtendsContentIntoTitleBar = true;
        //     让 XAML 内容延伸到系统标题栏所占的那块非客户区。窗口不再绘制默认的
        //     灰色标题栏，画面从窗口最顶端 (0,0) 开始铺，顶部那条区域改由应用自己的
        //     XAML 负责绘制，系统只保留窗口边框、阴影和圆角。
        //
        //   window.SetTitleBar(shell.TitleBarElement);
        //     把某个 UI 元素声明为「标题栏拖拽区」(caption region)。Uno/WinUI 会把这个
        //     元素的矩形上报给窗口，系统据此把它当作标题栏：按住可拖动窗口、双击可
        //     最大化/还原、右键弹出系统窗口菜单。它本身不绘制任何内容，只是"划地盘"。
        //     这里的 shell.TitleBarElement 就是 MainShell.xaml 第一行那个 36px 高的
        //     透明 Rectangle（x:Name="newtitlebar"），它和 Grid 的 TitleBarRow Height="36"
        //     一起构成自绘标题栏的占位区域。
        //
        // 为什么共享 shell 里会有这套设施：MainShell 是 WinApp 与 Desktop 共用的外壳。
        // WinApp（纯 WinAppSDK 商店包）需要自绘标题栏，所以 MainShell 预设了 36px 占位行，
        // 并对外暴露 TitleBarElement / IsTitleBarVisible 两个成员。Desktop 的 Skia 头
        // 当初直接照搬了同样的写法，而正是这两行触发了下面的 bug。
        //
        // ── 二、bug 后果（2026-12 实测：Uno 6.7 + net10.0-desktop + Windows）─────────
        // 启用上面两行后，整块 XAML 画面相对「命中区域」发生错位：
        //   · 渲染相对布局向上平移约 40px（≈ 标题栏高度，也 ≈ 一个导航项的高度）；
        //   · 纵向被拉伸约 1.06 倍（≈ 窗口高 / 客户区高），越往下偏得越多。
        //   实测拟合：绘制位置 = 1.0646 × 布局位置 − 41.9（采样 9 个导航项的中心点），
        //   而布局矩形、命中测试、指针坐标这三者本身是完全自洽的 1:1。
        // 直接表现就是「控件只有最下沿一点点才能点中」：
        //   · 40px 高的导航项，可见的那一项与可点的那一项正好差一个项高 ——
        //     点第 4 项「标签管理」的中心，实际命中第 3 项「全局搜索」；
        //   · 卡片列表、按钮、右键菜单、双击手势等所有依赖坐标的交互同样偏移；
        //   · 窗口还丢失了系统标题栏的最小化/最大化/关闭按钮（扩展标题栏把系统标题栏
        //     关掉了，而自绘的那 36px 占位里并没有画按钮）。
        // 排查难的地方在于：布局和命中都是对的，只有"画"是错的。用 TransformToVisual
        // 量矩形、或用自动化工具按矩形坐标点击，都会显示"完全对齐"，只有肉眼或截图才看得出。
        //
        // ── 三、错误原理 ───────────────────────────────────────────────────────
        // Skia 桌面头（Win32 后端）对 ExtendsContentIntoTitleBar 的实现不完整，
        // 把两个不同的坐标基准混用了：
        //   · 渲染侧：XAML 根视觉按「整个窗口矩形」铺满（窗口高 = 客户区高 + 标题栏高），
        //     所以根的原点和可用高度都变成了含非客户区的窗口矩形；
        //   · 指针侧：Win32 的 WM_MOUSEMOVE / WM_POINTER / WM_LBUTTONDOWN 在转成 XAML
        //     指针坐标时，仍按 GetClientRect 的客户区原点做 ScreenToClient，即客户区坐标系。
        // 于是"画"比"点"多出一个标题栏高度的原点差，同时可用高度变小导致纵向被
        // N/(N − captionH) 拉伸。数学上等价于只对渲染施加了一次仿射变换：
        //     y_render = y_hit × 窗口高 / 客户区高 − 标题栏高
        // 这正好复现了上面拟合出的斜率和截距。
        // 注意：这不是 XAML 写法、Background="Transparent"、ItemContainerStyle 之类的问题。
        // 去改布局只会让布局和画面一起被这个变换带歪，并不会修复错位。
        //
        // ── 四、其它目标框架是否受影响 ─────────────────────────────────────────
        // 只影响 net10.0-desktop（Skia/Win32 头）。net10.0-windows10.0.26100（WinApp
        // 走 WASDK 自己的窗口实现）不受影响，那边这两行必须保留且行为正常。
        // 因此修复方式是「只在 Desktop 头不启用」，而不是把 MainShell 的自绘标题栏设施删掉。
        //
        // ── 五、恢复条件（满足后才可以取消下面两行的注释）──────────────────────
        // 1) 升级 Uno 后临时恢复两行并实测：截图量出的绘制位置必须与 TransformToVisual
        //    得到的布局矩形逐项吻合（误差 ≤1px），否则 bug 仍在；
        // 2) 恢复时必须同时删掉下一行 shell.IsTitleBarVisible = false，否则自绘的 36px
        //    占位会和真实标题栏叠加，顶部多出一条空白（那块已被系统标题栏占用）；
        // 3) 若只是想要无边框自绘标题栏，优先考虑绕开 ExtendsContentIntoTitleBar 的方案
        //    （AppWindow / OverlappedPresenter.SetBorderAndTitleBar），同样要实测后才可用。
        // ──────────────────────────────────────────────────────────────────────
        // 以下两行在 Desktop(Skia) 头上有 bug，务必保持注释状态，不要取消注释：
        // window.ExtendsContentIntoTitleBar = true;
        // window.SetTitleBar(shell.TitleBarElement);

        // 现在用的是系统自带的标题栏（自带最小化/最大化/关闭按钮），MainShell 里那 36px 的
        // 自绘标题栏占位就没有意义了，收成 0 免得顶部留一条空白。
        // 该属性只作用于这个共享 shell 的外观：TitleBarRow 高度置 0 并把 newtitlebar 折叠；
        // WinApp 侧不经过这里，不受影响。
        #endregion
        shell.IsTitleBarVisible = false;
        window.AppWindow.SetIcon(Services.GetRequiredService<CoverHelper>().DefaultCoverUri);

        window.Content = shell;
        RootWindow = window;

        // 关窗即退出：Uno 的 X11 宿主在窗口关闭后不一定能把窗口注册表清空，
        // 主循环会一直空转导致进程（以及内置服务）不退出，这里挂上多层兜底。
        ShutdownGuard.Attach(window);

        // 退出前先优雅停止内置服务（Kestrel 收尾、端口由服务自己释放），
        // 服务没启动过或已停止时 StopAsync 直接返回。
        ShutdownGuard.SetCleanup(() =>
            Services.GetService<ASPNETCoreServer>()?.StopAsync() ?? Task.CompletedTask);

        // Linux(X11/XWayland) 上 Uno 6.7 把标题写进 latin-1 的 WM_NAME，中文会变成
        // "æœ¬å­..." 这种乱码（Windows 头正常，因为那边标题是 UTF-16）。这里再补一份
        // UTF-8 的 _NET_WM_NAME 让窗口管理器优先采用，详见 Desktop/Interop/X11WindowTitle.cs。
        // 两次调用：map 前是让 WM 一上来就读到正确标题，map 后是兜底 WM 在 map 时缓存了标题。
        X11WindowTitle.Apply(window, title);

        // 先激活窗口，让视觉树挂载到已激活的窗口根上。
        // Uno Skia 的手势识别（DoubleTapped / RightTapped）依赖控件所在的根已激活。
        window.Activate();

        X11WindowTitle.Apply(window, title);

        // 扫描文件夹统一以数据库为准；Debug 只额外把测试目录插到最前面，
        // 方便开发时先看到测试内容，不改变配置、数据库和 AppData 的位置。
        var folders = Services
            .GetRequiredService<DatabaseController>()
            .MangaFolder_GetAllPaths()
            .ToList();
#if DEBUG
        // 测试目录放最前：先移除再插入，数据库里若已登记同一路径也不会出现两个分组。
        folders.RemoveAll(x => x == TestMangaFolder);
        folders.Insert(0, TestMangaFolder);
#endif
        var factory = Services.GetRequiredService<MangaFactory>();
        factory.GetAllFolders(folders);

        // 数据加载完成后再创建并挂载主页面：保证 Bookcase.SwitchToGroup 拿到的 group 已有数据。
        // 若仍按旧顺序（先挂页面再加载数据），SwitchToGroup 会拷到空列表且之后无人刷新。
        await factory.StartInitial();
        var mainPage = Services.GetRequiredService<MainPage>();
        shell.SetPage<MainPage>(mainPage);

        mainPage.ServiceProvider = Services;
        // mainPage. NavigateToPage(StringsEnum.Bookcase);
    }
}
