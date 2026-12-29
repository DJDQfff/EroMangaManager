// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

using Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Collections.Generic;
using System.IO;

namespace Desktop.UserControls;

public sealed partial class MangasGridView : UserControl
{
    public static readonly DependencyProperty MangaSourceProperty = DependencyProperty.Register(
        nameof(MangaSource),
        typeof(IEnumerable<Manga>), // ✅ 改为强类型
        typeof(MangasGridView),
        new PropertyMetadata(null)
    );

    public IEnumerable<Manga> MangaSource
    {
        get => (IEnumerable<Manga>)GetValue(MangaSourceProperty);
        set => SetValue(MangaSourceProperty, value);
    }

    public MangasGridView()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty ItemTemplateIndexProperty =
        DependencyProperty.Register(
            nameof(ItemTemplateIndex),
            typeof(string),
            typeof(MangasGridView),
            new PropertyMetadata("Template0", OnItemTemplateIndexChanged)
        );

    public string ItemTemplateIndex
    {
        get => (string)GetValue(ItemTemplateIndexProperty);
        set => SetValue(ItemTemplateIndexProperty, value);
    }

    private static void OnItemTemplateIndexChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e
    )
    {
        if (d is MangasGridView control && e.NewValue is string templateKey)
        {
            if (
                control.Resources.TryGetValue(templateKey, out var resource)
                && resource is DataTemplate dt
            )
                control.gridview.ItemTemplate = dt;
            else
                System.Diagnostics.Debug.WriteLine(
                    $"[MangasGridView] Warning: DataTemplate '{templateKey}' not found in Resources."
                );
        }
    }

    public static readonly DependencyProperty MangaOperationViewModelProperty =
        DependencyProperty.Register(
            nameof(MangaOperationViewModel),
            typeof(MangaOperationViewModel),
            typeof(MangasGridView),
            new PropertyMetadata(null)
        );

    public MangaOperationViewModel MangaOperationViewModel
    {
        get => (MangaOperationViewModel)GetValue(MangaOperationViewModelProperty);
        set => SetValue(MangaOperationViewModelProperty, value);
    }

    /// <summary>
    /// 把列表滚回顶部（翻页后调用）。
    /// 真正承担滚动的是 GridView 内部模板里的 ScrollViewer：换掉 MangaSource 的项不会重置它的偏移，
    /// 而 ListViewBase.ScrollIntoView(..., Leading) 在这种 GridView 上并不会改变偏移，
    /// 所以这里直接取那个 ScrollViewer 把偏移置 0。
    /// 数据替换后布局尚未跑完，先等这一轮 UI 回调结束再改；Uno 的列表不会在后续布局里把偏移写回去。
    /// </summary>
    public void ScrollToTop()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (FindScrollViewer(gridview) is { } scroller)
                scroller.ChangeView(null, 0, null, true);
        });
    }

    /// <summary>在 GridView 的可视树里找承载滚动的 ScrollViewer（模板里名为 ScrollViewer）</summary>
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroller)
                return scroller;
            if (FindScrollViewer(child) is { } nested)
                return nested;
        }
        return null;
    }

    private void Grid_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is Grid { DataContext: Manga manga })
            // 直接调用，交给 ViewModel 里的 Exited 事件去处理重载
            MangaOperationViewModel.OpenWithCommand.Execute((manga, null));
    }


    /// <summary>
    /// 取出这个菜单对应的 Manga。
    /// WinUI 3 里 MenuFlyout 直接继承 FlyoutBase（不是 FrameworkElement），没有 DataContext，
    /// 所以不能再在 XAML 上用 DataContext="{x:Bind}" 把条目带进菜单（XamlCompiler 会报 WMC0011）。
    /// 优先用弹出目标：ContextFlyout 的目标就是模板里的那个 Grid，它的 DataContext 正是当前的 Manga；
    /// 万一目标为空（不同平台实现有差异），退回到子项自己显式绑定的 DataContext。
    /// </summary>
    private static Manga? ResolveManga(MenuFlyout flyout)
    {
        if (flyout.Target is FrameworkElement { DataContext: Manga fromTarget })
            return fromTarget;

        foreach (var item in flyout.Items)
        {
            if (item.DataContext is Manga fromItem)
                return fromItem;
        }

        return null;
    }

    private void MenuFlyout_Opening(object sender, object e)
    {
        if (sender is not MenuFlyout flyout) return;
        if (MangaOperationViewModel is null) return;
        if (ResolveManga(flyout) is not { } manga) return;

        // 「打开方式 / 移动」子菜单的可用性必须在每次打开菜单时重算：
        // MenuFlyoutSubItem.Loading 只在展开时触发，一旦被置为不可用就再也不会触发了，
        // 不在这里重置，用户新加了 exe 后子菜单会一直灰着。
        if (flyout.Items.SingleOrDefault(x => x.Name is "openwith") is MenuFlyoutSubItem { } openWithSub)
        {
            openWithSub.IsEnabled = MangaOperationViewModel.ExePaths.Count > 0;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "moveto") is MenuFlyoutSubItem { } moveToSub)
        {
            moveToSub.IsEnabled = MangaOperationViewModel.MangasGroups.Count > 0;
        }


        if (flyout.Items.SingleOrDefault(x => x.Name is "LocateItem") is MenuFlyoutItem { } locate)
        {
            locate.Command = MangaOperationViewModel.LocateMangaInFolderCommand;
            locate.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "OverviewInformation") is MenuFlyoutItem { } overview)
        {
            overview.Command = MangaOperationViewModel.ContentDialogCreater.OverviewInformationCommand;
            overview.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "Rename") is MenuFlyoutItem { } rename)
        {
            rename.Command = MangaOperationViewModel.RenameMangaCommand;
            rename.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "Export") is MenuFlyoutItem { } export)
        {
            export.Command = MangaOperationViewModel.ContentDialogCreater.ExportAsPDFCommand;
            export.CommandParameter = manga;
        }

        if (flyout.Items.SingleOrDefault(x => x.Name is "Delete") is MenuFlyoutItem { } delete)
        {
            delete.Command = MangaOperationViewModel.DeleteCommand;
            delete.CommandParameter = manga;
        }
    }

    private void openwith_Loading(FrameworkElement sender, object args)
    {
        if (sender is not MenuFlyoutSubItem { DataContext: Manga manga } subItem) return;

        subItem.Items.Clear();

        var ways = MangaOperationViewModel.ExePaths;

        // 没有任何自定义打开方式时不能再展开：清空 Items 后子菜单仍会飞出一个空白框。
        // 正常情况下 MenuFlyout_Opening 已经把它禁用了，这里再兜一次底。
        subItem.IsEnabled = ways.Count > 0;
        if (ways.Count == 0) return;

        foreach (var way in ways)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileNameWithoutExtension(way) };
            subItem.Items.Add(item);

            // 必须把 way 带进命令：原来这里传的是 null，会退化成"用默认方式打开"，
            // 也就是点哪一项都走 DefaultWay，选中项形同虚设。
            item.Click += (_, _) => MangaOperationViewModel.OpenWithCommand.Execute((manga, way));
        }
    }

    private void moveto_Loading(FrameworkElement sender, object args)
    {
        if (sender is not MenuFlyoutSubItem { DataContext: Manga manga } subItem) return;

        subItem.Items.Clear();

        var ways = MangaOperationViewModel.MangasGroups;

        subItem.IsEnabled = ways.Count > 0;
        if (ways.Count == 0) return;

        foreach (var way in ways)
        {
            var item = new MenuFlyoutItem { Text = way.FolderPath };
            subItem.Items.Add(item);

            if (way.FolderPath == manga.FolderPath)
            {
                item.IsEnabled = false;
                continue;
            }

            item.Click += async (_, _) =>
                await MangaOperationViewModel.MoveManga(manga, way);
        }
    }
}