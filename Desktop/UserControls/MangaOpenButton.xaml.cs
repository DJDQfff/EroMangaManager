using System.Collections.Specialized;

namespace Desktop.UserControls;

/// <summary>
/// 工具栏上的「默认打开方式」切换按钮，按候选数量在三态之间切换。
/// </summary>
/// <remarks>
/// 设计要点：
/// 1. 菜单用 MenuFlyout，项在 Opening 时按 <see cref="SettingViewModel.ExePaths" /> 现场生成，
///    不再把 ListBox 塞进 Flyout。ListBox 依赖 ItemsPanel 测量和容器生成，在 Popup 的自动尺寸
///    测量下容易量成 0 高度，表现就是"点开是一个空菜单"。
/// 2. 形态由数量决定，见 <see cref="UpdateState" />：0 个隐藏、1 个退化成禁用的普通按钮、
///    ≥2 个才是下拉按钮。不要在这里或调用处写死 Width，否则文字加箭头会被裁切。
/// 3. 按钮文字是算出来的而不是直接绑 DefaultWay，因为 DefaultWay 为空（用系统关联程序打开）时
///    不能显示空白，否则只有一个 exe 又没选中默认方式时会出现空内容、不可交互的方块。
/// </remarks>
public sealed partial class MangaOpenButton : UserControl
{
    private readonly SettingViewModel viewModel = App.Services.GetRequiredService<SettingViewModel>();

    public MangaOpenButton()
    {
        this.InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 页面可能被反复创建，先退订防重复
        viewModel.ExePaths.CollectionChanged -= OnExePathsChanged;
        viewModel.ExePaths.CollectionChanged += OnExePathsChanged;

        viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;

        UpdateState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        viewModel.ExePaths.CollectionChanged -= OnExePathsChanged;
        viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnExePathsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        UpdateState();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 在设置页切换默认方式后，工具栏上的文字要跟着变
        if (e.PropertyName == nameof(SettingViewModel.DefaultWay)) UpdateState();
    }

    /// <summary>
    /// 按 <see cref="SettingViewModel.ExePaths" /> 的数量决定控件形态和显示文字：
    /// 0 个 → 隐藏；1 个 → 禁用的普通按钮（只展示当前方式）；≥2 个 → 下拉菜单。
    /// </summary>
    private void UpdateState()
    {
        var count = viewModel.ExePaths.Count;

        // 一个可用方式都没有：控件没有信息量
        if (count == 0)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;

        var text = GetDisplayText();
        SingleWayButton.Content = text;
        OpenWayButton.Content = text;

        // 只有一个方式时没有可切换的对象，退化成普通按钮，既不弹菜单也不给下拉箭头
        var single = count == 1;
        SingleWayButton.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
        OpenWayButton.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 按钮上显示的文字。
    /// DefaultWay 为空表示"用系统关联程序打开"（MangaOperation.OpenWith 的空值分支），
    /// 这时必须显示「系统关联」而不是空字符串；DefaultWay 有值但已不在列表里时照样按它显示，
    /// 因为那才是双击时真正会被启动的 exe。
    /// </summary>
    private string GetDisplayText()
    {
        var way = viewModel.DefaultWay;

        return string.IsNullOrWhiteSpace(way)
            ? StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.OSRelated))
            : Path.GetFileNameWithoutExtension(way);
    }

    private void OnOpenWayMenuOpening(object sender, object e)
    {
        OpenWayMenu.Items.Clear();

        foreach (var way in viewModel.ExePaths)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = Path.GetFileNameWithoutExtension(way),
                GroupName = nameof(MangaOpenButton),
                IsChecked = way == viewModel.DefaultWay,
                Tag = way,
            };

            item.Click += OnOpenWayItemClick;
            OpenWayMenu.Items.Add(item);
        }
    }

    private void OnOpenWayItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string way })
        {
            viewModel.DefaultWay = way;
        }
    }
}
