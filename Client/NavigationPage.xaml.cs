using Core.Interfaces;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Client;

public sealed partial class NavigationPage : Page, IPageNavigatedToCall
{
    public RemoteMangaViewModel ViewModel { get; }

    public NavigationPage(RemoteMangaViewModel remoteMangaViewModel)
    {
        InitializeComponent();

        ViewModel = remoteMangaViewModel;
    }

    public async Task OnNavigatedToAsync(object? _)
    {
        await ViewModel.GetGroups();

        await ViewModel.SelectFirst();
    }

    /// <summary>是否有下载正在进行：下载期间忽略重复点击，避免同一个本子被下载两遍</summary>
    private bool _isOpeningManga;

    /// <summary>当前弹出菜单所属的本子，在菜单 Opening 时使用</summary>
    private Manga? _currentManga;

    /// <summary>最近一次长按的时间戳：长按后松开可能还会触发 ItemClick，用它来过滤</summary>
    private long _lastHoldingTimestamp;

    private async void Gridview_ItemClick(object _, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Manga manga || _isOpeningManga)
            return;

        // 长按是为了弹出菜单，不应该同时触发打开本子
        if (Environment.TickCount64 - _lastHoldingTimestamp < 1000)
            return;

        _isOpeningManga = true;
        var container = MangaListView.ContainerFromItem(manga) as ListViewItem;
        //var grid = container?.FindFirstDescendant<Grid>();
        var progressbar = container?.FindName("progressbar") as ProgressBar;
        if (progressbar is not null)
            progressbar.Visibility = Visibility.Visible;

        try
        {
            await ViewModel.OpenAsync(manga);
        }
        catch (Exception ex)
        {
            // 以前这里异常被 async void 吞掉，界面看上去就是“点了没反应”
            ShowErrorDebug.ShowErrorContentDialog($"打开「{manga.Name}」失败：{ex.Message}");
        }
        finally
        {
            if (progressbar is not null)
                progressbar.Visibility = Visibility.Collapsed;
            _isOpeningManga = false;
        }

        //TODO 下面可以显示下载进度，但安卓端有问题，暂时先直接下载后打开
        // 1.下载速度跑不满
        //2. progress.Report()调用会影响下载速度。，即便不使用progress.Report()，下载速度也只有2M多，怀疑是因为每次读写都要调用UI线程的关系。
        // 3.频繁调用性能网速更低，怀疑是因为每次读写都要调用UI线程的关系。

        // 此方法在安卓端错误
        //var root = container.ContentTemplateRootas StackPanel;
        //var progressbar = root?.FindName("progressbar") as ProgressBar;

        //var progressbar = container?.FindFirstDescendant<ProgressBar>();

        //IProgress<float> progress = new Progress<float>(value =>
        //{
        //    // 这里的代码会自动运行在 UI 线程上
        //    progressbar.Value = value;

        //});
        //// 1. 先获取响应头，不要直接读内容流
        //var response = await ViewModel.GetAsync($"/downloads/{manga.Guid}", HttpCompletionOption.ResponseHeadersRead);
        //response.EnsureSuccessStatusCode();

        //// 2. 获取总/近似大小(文件夹则按近似大小，单文件则按实际大小)，以之为进度条最大值。
        //long estimatedSize = 0;
        //if (response.Content.Headers.ContentLength.HasValue)
        //{
        //    estimatedSize = response.Content.Headers.ContentLength.Value;
        //}
        //else if (response.Headers.TryGetValues("X-Estimated-Size", out var values))
        //{
        //    estimatedSize = long.Parse(values.FirstOrDefault());
        //}
        //// 若大小为0，则不启用进度条
        //if (estimatedSize != 0)
        //{
        //    progressbar.Visibility = Visibility.Visible;
        //    progressbar.Maximum = (double)estimatedSize;

        //}

        //using var networkstream = await response.Content.ReadAsStreamAsync();
        //using (var fileStream = await storagefile.OpenStreamForWriteAsync())
        //{
        //    var buffer = new byte[1048576]; // 64KB 缓冲区，提高下载速度。可选 1048576  65536
        //    long bytesRead = 0;
        //    int read;

        //    while ((read = await networkstream.ReadAsync(buffer, 0, buffer.Length)) > 0)
        //    {
        //        await fileStream.WriteAsync(buffer, 0, read);

        //        bytesRead += read;

        //        // 3. 报告进度 (如果是 null 则跳过)
        //        //if (estimatedSize > 0 && progress != null)
        //        //{
        //        //    // 计算百分比，这是默认progressbar是最大100的时候，不用了
        //        //    //float percent =  (float)bytesRead / totalBytes.Value*100;

        //        //    progress.Report(bytesRead);
        //        //}
        //    }
        //    //progress.Report(estimatedSize); // 确保最后报告完成

        //}

        //AndroidOperation.Open(storagefile);
    }

    //private void Image_Loaded(object sender, RoutedEventArgs e)
    //{
    //    var image = sender as Image;
    //    var manga = image.DataContext as MangaDTO;
    //    var uri = new System.Uri($"{ViewModel.BaseAddress}covers/{manga.Guid}");
    //    image.Source = new BitmapImage(uri);
    //}

    private async void Numberbox_ValueChanged(NumberBox _, NumberBoxValueChangedEventArgs args)
    {
        //if (navigationview.SelectedItem is MangasGroupDTO selectedGroup)
        //{
        //    var count = ViewModel.Mangas.Count;

        //    var newvalue = (int)args.NewValue;

        //    var oldvalue = (int)args.OldValue;

        //    if (newvalue > oldvalue)
        //    {
        //        await ViewModel.UpdateCollection(
        //            selectedGroup,
        //            (newvalue - 2) * ViewModel.DisplayAmount + count
        //        );
        //    }
        //    else
        //    {
        //        await ViewModel.UpdateCollection(
        //            selectedGroup,
        //            (newvalue - 1) * ViewModel.DisplayAmount + count
        //        );
        //    }
        //}
    }

    /// <summary>用于把菜单挂在长按/右键位置上的 1x1 透明锚点</summary>
    private Border? _menuAnchor;

    /// <summary>长按 manga 项：在长按位置弹出右键菜单</summary>
    private void MangaItem_Holding(object sender, HoldingRoutedEventArgs e)
    {
        _lastHoldingTimestamp = Environment.TickCount64;

        // 只在长按识别成功时弹出，避免开始/取消阶段重复触发
        if (e.HoldingState != HoldingState.Started)
            return;

        if (sender is FrameworkElement { DataContext: Manga manga })
            ShowMangaMenu(manga, e.GetPosition(MenuAnchorCanvas));

        e.Handled = true;
    }

    /// <summary>桌面端鼠标右键 manga 项：弹出右键菜单</summary>
    private void MangaItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Manga manga })
            ShowMangaMenu(manga, e.GetPosition(MenuAnchorCanvas));

        e.Handled = true;
    }

    private void ShowMangaMenu(Manga manga, Windows.Foundation.Point position)
    {
        if (Resources["MangaMenuFlyout"] is not MenuFlyout flyout)
            return;

        // 不用 FlyoutShowOptions.Position：Uno 对 MenuFlyout + 触控输入会把弹层放到触控点上方；
        // 改为把 1x1 透明锚点放到触控/右键位置，再让菜单相对锚点向下弹出，
        // 下方空间不足时由 PopupPanel 自动翻转。
        _menuAnchor ??= new Border { Width = 1, Height = 1 };
        if (_menuAnchor.Parent is null)
            MenuAnchorCanvas.Children.Add(_menuAnchor);
        Canvas.SetLeft(_menuAnchor, position.X);
        Canvas.SetTop(_menuAnchor, position.Y);

        _currentManga = manga;
        flyout.ShowAt(
            _menuAnchor,
            new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft }
        );
    }

    private void SharedMangaFlyout_Opening(object sender, object _)
    {
        if (sender is MenuFlyout menuFlyout && _currentManga is { } currentManga)
        {
            // 1. 处理“删除”菜单项的 Command
            var deleteMenuItem = menuFlyout
                .Items.OfType<MenuFlyoutItem>()
                .FirstOrDefault(x => x.Name == "DeleteMenuItem");
            // 直接访问当前页面的 ViewModel，把 Command 赋给它
            deleteMenuItem?.Command = ViewModel.DeleteCommand;
            deleteMenuItem?.CommandParameter = currentManga;

            // 2. 处理“搜索Tag”子菜单（保持之前的逻辑）
            //  找到那个占位的子菜单
            var tagSubItem = menuFlyout
                .Items.OfType<MenuFlyoutSubItem>()
                .FirstOrDefault(x => x.Name == "TagSubItem");

            if (tagSubItem != null)
            {
                // 清空旧数据并重新生成（因为是在 Opening 阶段，不会引起视觉闪烁）
                tagSubItem.Items.Clear();

                foreach (var tag in currentManga.Tags)
                {
                    var menuItem = new MenuFlyoutItem
                    {
                        Text = tag,
                        Command = ViewModel.SearchByTagCommand,
                        CommandParameter = tag,
                    };
                    tagSubItem.Items.Add(menuItem);
                }
            }

            // 3. 处理“移动到”子菜单（功能尚不完善，暂时注释）
            //var movetoItem = menuFlyout
            //    .Items.OfType<MenuFlyoutSubItem>()
            //    .FirstOrDefault(x => x.Name == "moveto");
            //if (movetoItem != null)
            //{
            //    movetoItem.Items.Clear();

            //    foreach (var tag in ViewModel.Groups)
            //    {
            //        var menuItem = new MenuFlyoutItem
            //        {
            //            Text = tag.Name,
            //            DataContext = tag,
            //            //Command = ViewModel.SearchByTagCommand,
            //            CommandParameter = tag,
            //        };
            //        movetoItem.Items.Add(menuItem);
            //    }
            //}
        }
    }

    //private void moveto_Loading(FrameworkElement sender, object args)
    //{
    //    if (sender is not MenuFlyoutSubItem item)
    //        return;

    //    if (
    //        item
    //            .Items.OfType<MenuFlyoutItem>()
    //            .FirstOrDefault(x => x.DataContext == ViewModel.SelectedGroup)
    //        is { } selectedGroupItem
    //    )
    //        selectedGroupItem.IsEnabled = false;
    //}
}