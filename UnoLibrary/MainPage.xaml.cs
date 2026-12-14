// https://go.microsoft.com/fwlink/?LinkId=402352&clcid=0x804
// 上介绍了“空白页”项模板

namespace UnoLibrary;

/// <summary> 可用于自身或导航至 Frame 内部的空白页。 </summary>
public sealed partial class MainPage : Page
{
    public IServiceProvider ServiceProvider { get; set; } = null!;
    private IPages Pages { get; set; } = null!;

    /// <summary>
    ///
    /// </summary>
    public MainPage(IPages pages)
    {
        InitializeComponent();
        Pages = pages;
        MainNavigationView.MenuItemsSource = pages.MainPages;

        MainNavigationView.FooterMenuItemsSource = pages.FooterPages;
        
        Loaded+= (s,e)=>       NavigateToPage(StringsEnum.Bookcase);
    }



    private void MainNavigationView_ItemInvoked(
        NavigationView sender,
        NavigationViewItemInvokedEventArgs args
    )
    {
        if (args.IsSettingsInvoked)
        {
            //NavigateToPage<SettingPage>();
            NavigateToPage(StringsEnum.Setting);
            return;
        }

        if (
            args.InvokedItemContainer is NavigationViewItem
            {
                DataContext: NavigationItem navigationItem
            }
        )
        {
            var page = ServiceProvider.GetRequiredService(navigationItem.Page);
            PageContainer.Content = null;
            PageContainer.Content = page;
        }
    }

    public object NavigateToPage(StringsEnum uid)
    {
        var item = Pages.Find(uid);
        var page = ServiceProvider.GetRequiredService(item.Page);
        SelectNavigationItem(item);
        // 已经是当前页面就跳过重新挂载：Content 先置 null 再赋值会把页面整棵可视树卸载再挂载，
        // 正在进行的异步加载（如封面下载）会被打断，导致封面空白。
        if (!ReferenceEquals(PageContainer.Content, page))
        {
            PageContainer.Content = null;
            PageContainer.Content = page;
        }
        return page;
    }

    public async Task<TPage> NavigateToPage<TPage>(object? parameter = null)
        where TPage : Page
    {
        var page = ServiceProvider.GetRequiredService<TPage>();

        // 选中菜单项的逻辑与 page 实例无关，只依赖类型；SettingPage 改选内置 SettingsItem。
        SelectNavigationItem(Pages.Find<TPage>());
        // 同上：避免重复导航到同一页面时打断封面等异步加载
        if (!ReferenceEquals(PageContainer.Content, page))
        {
            PageContainer.Content = null;
            PageContainer.Content = page;
        }

        if (page is IPageNavigatedToCall navigatable)
            await navigatable.OnNavigatedToAsync(parameter);

        return page;
    }

    /// <summary>
    /// 把 NavigationView 选中项同步成给定导航项。
    /// 设置页不在 MenuItemsSource 里，改选内置 SettingsItem 才能真正高亮。
    /// </summary>
    private void SelectNavigationItem(NavigationItem item)
    {
        MainNavigationView.SelectedItem =
            item.Page == Pages.SettingPage.Page
                ? MainNavigationView.SettingsItem
                : item;
    }
}