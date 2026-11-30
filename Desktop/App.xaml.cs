// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.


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

    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        InitializeComponent();
    }

    private void ConfigureServices(LaunchActivatedEventArgs args)
    {
        var appBuilder = this.CreateBuilder(args)
            .Configure(host =>
            {
                host.UseLocalization()
                    .ConfigureServices((context, services) =>
                    {
                        //services.AddSingleton<SimpleService>();
                        services.AddSingleton<IPages, Pages>();
                        //无其他依赖项
                        services.AddSingleton<ASPNETCoreServer>();
                        services.AddTransient<ClipboardHelper>();
                        services.AddTransient<ZipEntryHelper>();
                        services.AddTransient<MangaStreamProvider>();
                        services.AddTransient<Exporter>();
                        services.AddTransient<MangaIO, MangaIO_WinAppSDK>();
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
                        services.AddTransient<IrregularNameSearch>();
                        services.AddSingleton<ServerPage>();
                        services.AddSingleton<INotifier, Notifier>();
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
                    });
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
                _ => "zhCN",
            };
        // TODO 这是以前winapp的切换语言的方法，改道uno后还没替代方案
        // Windows.ApplicationModel.Resources.Core.ResourceContext.SetGlobalQualifierValue(
        //     "Language",
        //     language
        // );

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
        var window = new Window
        {
            Title = StringsExtension.ResourceLoader.GetString("AppDisplayName"),
        };
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(shell.TitleBarElement);
        window.AppWindow.SetIcon(Services.GetRequiredService<CoverHelper>().DefaultCoverUri);
        window.Content = shell;
        RootWindow = window;

        // 先激活窗口，让视觉树挂载到已激活的窗口根上。
        // Uno Skia 的手势识别（DoubleTapped / RightTapped）依赖控件所在的根已激活。
        window.Activate();

#if DEBUG
        // net10.0-desktop 是跨平台 TFM，同一 DLL 要跑在 Windows/Linux 上，
        // 编译期不确定运行平台（无 WINDOWS/LINUX 符号），因此用运行时检测区分测试目录。
        string[] folders = OperatingSystem.IsWindows()
            ? ["D:/test"]
            : ["/mnt/Storage/test"];
#else
        var folders = Services.GetRequiredService<DatabaseController>().MangaFolder_GetAllPaths();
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