using System.Collections.Specialized;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Desktop.Views;

public sealed partial class Bookcase : Page, INotifyPropertyChanged, IPageNavigatedToCall
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly SettingViewModel settingViewModel;
    private readonly CoverSetter CoverSetter;
    private readonly MangaOperationViewModel MangaOperationViewModel;
    private readonly ObservableCollectionVM ObservableCollectionVM;
    private readonly SearchFilterViewModelFactory _filterFactory;

    /// <summary>TokenizingTextBox 的建议源（UI 自己维护）</summary>
    public ObservableCollection<string> AvailableTagsForUI { get; } = [];

    /// <summary>当前页面的筛选/分页 VM</summary>
    public SearchFilterViewModel? FilterVm
    {
        get;
        private set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilterVm)));
        }
    }

    /// <summary>当前选中的 group（仅用于 ComboBox 显示/切换）</summary>
    private MangasGroup? _currentGroup;

    /// <summary>当前排序字段（None 表示不排序）</summary>
    private MangaSortMode _sortMode = MangaSortMode.None;

    /// <summary>当前排序是否逆序</summary>
    private bool _sortDescending;

    /// <summary>每页数量可选值（固定档位）</summary>
    private static readonly int[] PageSizeOptions = [20, 40, 60];

    private int _pageSize = 20;

    /// <summary>
    /// ComboBox 选中项与 AppConfig.General.DefaultBookcaseFolder 的映射。
    /// 不直接绑配置，是为了在 Debug 下拦住测试目录的回写：测试目录只是运行时多出来的分组，
    /// 选中它不能改动 AppConfig.ini；Release 下行为与直接绑配置一致。
    /// </summary>
    public string? SelectedFolderPath
    {
        get => settingViewModel.AppConfig.General.DefaultBookcaseFolder;
        set
        {
#if DEBUG
            if (value == App.TestMangaFolder)
                return;
#endif
            settingViewModel.AppConfig.General.DefaultBookcaseFolder = value!;
        }
    }

    public Bookcase(
        SettingViewModel _settingViewModel,
        MangaOperationViewModel _mangaOperationViewModel,
        ObservableCollectionVM _observableCollectionVM,
        CoverSetter _coversetter,
        SearchFilterViewModelFactory filterFactory
    )
    {
        InitializeComponent();
        CoverSetter = _coversetter;
        settingViewModel = _settingViewModel;
        MangaOperationViewModel = _mangaOperationViewModel;
        ObservableCollectionVM = _observableCollectionVM;
        ObservableCollectionVM.EventAfterDeleteMangaSource += manga =>
            FilterVm?.DisplayMangas.Remove(manga);
        ObservableCollectionVM.EventAfterMoveMangaSource += manga =>
            FilterVm?.DisplayMangas.Remove(manga);
        // 文件夹被移除（Library 页删除扫描文件夹等）时同步关闭当前书架
        ObservableCollectionVM.MangasGroups.CollectionChanged += OnMangasGroupsChanged;

        _filterFactory = filterFactory;

        // 同步视图模板单选项到当前配置（Template0 = 缩略图，Template1 = 标签）
        DataTemplateRadio.SelectedIndex =
            settingViewModel.AppConfig.General.MangasGridViewDataTemplateKey == "Template1" ? 1 : 0;

        // 每页数量按钮初始状态
        UpdatePageSizeButtonsUI();

        // 每次进入页面（含启动、从 Library 跳转回来）都对齐一次页面状态
        Loaded += async (_, _) => await SyncStateAsync();
    }

    #region 切换文件夹 / 分组

    private async void Combochangefolder_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e
    )
    {
        // 每次 SwitchToGroup 都会把 ComboBox 的选中项同步成当前 group，
        // 这里跳过同一个 group，避免自己触发自己造成重复加载
        if (
            e.AddedItems.Count > 0
            && e.AddedItems[0] is MangasGroup g
            && !ReferenceEquals(g, _currentGroup)
        )
            await SwitchToGroup(g);
    }

    /// <summary>切换到一个 group：建 VM、刷新、加载封面</summary>
    public async Task SwitchToGroup(MangasGroup group)
    {
        _currentGroup = group;

        FilterVm = _filterFactory.CreateForGroup(group);

        // 清空标签控件（新 VM 的 RequiredTags 是空的）
        //await TagTokenizingTextBox.ClearAsync();
        FilterVm.RequiredTags.Clear();
        // 初始：第 1 页，沿用当前每页数量与排序
        FilterVm.PageSize = _pageSize;
        FilterVm.SortMode = _sortMode;
        FilterVm.SortDescending = _sortDescending;
        FilterVm.CurrentPage = 1;
        UpdatePageSizeButtonsUI();
        FilterVm.RefreshDisplay();

        UpdateHintVisibility();
        // 从 Library 跳转进来时不会经过 ComboBox，这里补一次选中同步
        SyncComboSelection(group);

        await CoverSetter.MultiLoadWork(FilterVm.DisplayMangas, true, true);
        FilterVm.SortDisplay();
    }

    /// <summary>导航参数入口：传入 MangasGroup 时切换到对应书架。</summary>
    public async Task OnNavigatedToAsync(object? parameter)
    {
        if (parameter is MangasGroup group)
            await SwitchToGroup(group);
    }

    /// <summary>
    /// 把 ComboBox 的选中项同步成指定 group。
    /// 避免"内容已切换，但 ComboBox 还是旧值/空值"。
    /// </summary>
    private void SyncComboSelection(MangasGroup group)
    {
        if (!ReferenceEquals(combochangefolder.SelectedItem, group))
            combochangefolder.SelectedItem = group;
    }

    /// <summary>
    /// 页面进入时对齐状态：
    /// 1. 已有内容（如从 Library 跳转、或 ComboBox 初始选中已生效）→ 把 ComboBox 选中项同步过来；
    /// 2. 没有内容（ComboBox 的初始双向绑定在某些时序下不会选中默认文件夹）→ 按配置里的默认文件夹兜底进入；
    /// 3. 都没有则显示"未选择文件夹"空状态。
    /// </summary>
    private async Task SyncStateAsync()
    {
        if (FilterVm is not null)
        {
            if (_currentGroup is not null)
                SyncComboSelection(_currentGroup);

            UpdateHintVisibility();
            return;
        }

#if DEBUG
        // Debug 下默认打开测试目录（App.OnLaunched 把它插在扫描列表最前）。
        // 它只存在于内存分组里，下面的选中回写会把它挡掉，不会写进 AppConfig.ini。
        var testGroup = ObservableCollectionVM.MangasGroups.FirstOrDefault(x =>
            x.FolderPath == App.TestMangaFolder
        );
        if (testGroup is not null)
        {
            await SwitchToGroup(testGroup);
            return;
        }
#endif

        string? path = settingViewModel.AppConfig.General.DefaultBookcaseFolder;
        var group = string.IsNullOrWhiteSpace(path)
            ? null
            : ObservableCollectionVM.MangasGroups.SingleOrDefault(x => x.FolderPath == path);

        if (group is not null)
            await SwitchToGroup(group);
        else
            UpdateHintVisibility();
    }

    /// <summary>
    /// 分组集合变化：当前显示的文件夹已被移除（如在 Library 页删除扫描文件夹）时关闭书架
    /// </summary>
    private void OnMangasGroupsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Clear 触发的是 Reset，拿不到被移除的项，统一按"当前 group 是否还在集合里"判断
        if (_currentGroup is null)
            return;

        if (ObservableCollectionVM.MangasGroups.Contains(_currentGroup))
            return;

        CloseCurrentGroup();
    }

    /// <summary>关闭当前书架显示，回到"未选择文件夹"的空状态</summary>
    private void CloseCurrentGroup()
    {
        _currentGroup = null;
        // 置空后 x:Bind 会把列表清空，空状态覆盖层随之显示
        FilterVm = null;
        UpdateHintVisibility();
    }

    #endregion

    #region 每页数量 / 翻页

    private async void PageSizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag } || !int.TryParse(tag, out var pageSize))
            return;
        if (!PageSizeOptions.Contains(pageSize))
            return;

        _pageSize = pageSize;
        UpdatePageSizeButtonsUI();

        var vm = FilterVm;
        if (vm is null || vm.PageSize == pageSize)
            return;

        vm.PageSize = pageSize;
        vm.CurrentPage = 1;
        vm.RefreshDisplay();
        vm.SortDisplay();

        numberbox.Value = 1;
        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (!ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
    }

    private void UpdatePageSizeButtonsUI()
    {
        PageSize20Button.IsChecked = _pageSize == 20;
        PageSize40Button.IsChecked = _pageSize == 40;
        PageSize60Button.IsChecked = _pageSize == 60;
    }

    private async void Numberbox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (FilterVm is null)
            return;
        int page = (int)args.NewValue;
        // 在bookcase初次加载时，会和combobox的change事件同时触发，导致加载两次
        // 进行判断，避免重复加载
        // 值和当前页相同，不刷新（避免首次初始化时重复 MultiLoadWork）
        if (page == FilterVm.CurrentPage)
            return;

        FilterVm.CurrentPage = page;
        FilterVm.RefreshDisplay();
        // 新一页的数据替换不会重置内部 ScrollViewer 的偏移，这里显式回到顶部
        Bookcase_GridView.ScrollToTop();

        UpdateHintVisibility();

        await CoverSetter.MultiLoadWork(FilterVm.DisplayMangas, true, true);
        FilterVm.SortDisplay();
    }

    #endregion

    #region 筛选按钮

    private async void ApplyFilter_Click(object sender, RoutedEventArgs e)
    {
        if (FilterVm is null)
            return;

        CollectFilterFromUI(); // 把 UI 上的条件写进 FilterVm
        FilterVm.ApplyFilterAndRefresh();

        numberbox.Value = 1;
        numberbox.Maximum = Math.Max(1, FilterVm.PageCount);

        UpdateHintVisibility();
        FilterFlyout.Hide();

        await CoverSetter.MultiLoadWork(FilterVm.DisplayMangas, true, true);
        FilterVm.SortDisplay();
    }

    private async void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        if (FilterVm is null)
            return;

        // 清控件 → 触发 TokenItemChanged → 清 VM.RequiredTags
        FilterVm.RequiredTags.Clear();
        ResetFilterUI();
        FilterVm.ClearFilterAndRefresh();

        numberbox.Value = 1;
        numberbox.Maximum = Math.Max(1, FilterVm.PageCount);

        UpdateHintVisibility();

        await CoverSetter.MultiLoadWork(FilterVm.DisplayMangas, true, true);
        FilterVm.SortDisplay();
    }

    #endregion

    #region 筛选 UI <-> VM

    /// <summary>把 XAML 上的控件状态写进 FilterVm</summary>
    private void CollectFilterFromUI()
    {
        if (FilterVm is null)
            return;

        FilterVm.NameKeyword = ChkName.IsChecked == true ? TxtName.Text ?? "" : "";
        FilterVm.FilterByChapterName = ChkChapterName.IsChecked == true;
        FilterVm.ChapterNameKeyword =
            ChkChapterName.IsChecked == true ? TxtChapterName.Text ?? "" : "";
        FilterVm.FilterByFileSize = ChkSize.IsChecked == true;
        FilterVm.MinFileSize = long.TryParse(TxtSizeMin.Text, out var mn) ? mn * 1024 * 1024 : 0;
        FilterVm.MaxFileSize = long.TryParse(TxtSizeMax.Text, out var mx) ? mx * 1024 * 1024 : 0;

        FilterVm.FilterByChapterAmount = ChkChapter.IsChecked == true;
        FilterVm.MinChapterAmount = int.TryParse(TxtChapterMin.Text, out var cmn)
            ? Math.Max(1, cmn)
            : 1;
        FilterVm.MaxChapterAmount = int.TryParse(TxtChapterMax.Text, out var cmx) ? cmx : 0;

        FilterVm.FileTypes.Clear();
        foreach (var cb in FilterTypePanel.Children.OfType<CheckBox>())
            if (cb.IsChecked == true && cb.Tag is string tag && !string.IsNullOrEmpty(tag))
                FilterVm.FileTypes.Add(tag);

        if (FilterVm.FileTypes.Count == 0) // 兜底：至少一个
        {
            FilterVm.FileTypes.Add("__folder__");
            FilterVm.FileTypes.Add(".zip");
        }
    }

    /// <summary>把 UI 控件复位到默认</summary>
    private void ResetFilterUI()
    {
        ChkName.IsChecked = false;
        TxtName.Text = "";
        ChkChapterName.IsChecked = false;
        TxtChapterName.Text = "";
        ChkSize.IsChecked = false;
        TxtSizeMin.Text = "";
        TxtSizeMax.Text = "";
        ChkChapter.IsChecked = false;
        TxtChapterMin.Text = "";
        TxtChapterMax.Text = "";
        ChkFolder.IsChecked = true;
        ChkZip.IsChecked = true;
        // 标签控件由调用方负责清空（ClearFilter_Click 里 await ClearAsync）
    }

    /// <summary>类型至少勾一个</summary>
    private void TypeCheckBox_Unchecked(object sender, RoutedEventArgs e)
    {
        if (ChkFolder.IsChecked != true && ChkZip.IsChecked != true)
            if (sender is CheckBox cb)
                cb.IsChecked = true;
    }

    #endregion

    #region 标签筛选

    /// <summary>输入验证：只允许已存在的标签</summary>
    private void TagTokenBox_TokenItemAdding(
        TokenizingTextBox sender,
        TokenItemAddingEventArgs args
    )
    {
        if (FilterVm is null)
        {
            args.Cancel = true;
            return;
        }

        var t = args.TokenText;
        if (!FilterVm.AvailableTags.Contains(t, StringComparer.OrdinalIgnoreCase))
            args.Cancel = true;
    }

    /// <summary>用户手动增删 token 后，同步回 VM</summary>
    private void TagTokenBox_TokenItemChanged(TokenizingTextBox sender, object args)
    {
        //if (FilterVm is null)
        //    return;

        //FilterVm.RequiredTags.Clear();
        //foreach (var item in TagTokenizingTextBox.SelectedItems.OfType<string>())
        //    FilterVm.RequiredTags.Add(item);
    }

    /// <summary>输入时过滤建议</summary>
    private void TagTokenizingTextBox_TextChanged(
        AutoSuggestBox sender,
        AutoSuggestBoxTextChangedEventArgs args
    )
    {
        if (FilterVm is null)
            return;

        FilterVm.FiltTags(TagTokenizingTextBox.Text, AvailableTagsForUI);
    }

    #endregion

    #region 空状态

    private void UpdateHintVisibility()
    {
        // 未选择文件夹：只隐藏漫画列表、显示空状态覆盖层。
        // CommandBar（含切换文件夹的 ComboBox）必须保持可见，否则用户无法选择文件夹。
        bool noFolderSelected = FilterVm is null;

        BookcaseCommandBar.Visibility = Visibility.Visible;
        Bookcase_GridView.Visibility = noFolderSelected ? Visibility.Collapsed : Visibility.Visible;
        Bookcase_EmptyOverlay.Visibility = noFolderSelected ? Visibility.Visible : Visibility.Collapsed;

        if (noFolderSelected)
        {
            Bookcase_HintTextBlock.Visibility = Visibility.Collapsed;
            return;
        }

        Bookcase_HintTextBlock.Text = /* NoMatchResult */
            "无匹配结果";
        Bookcase_HintTextBlock.Visibility =
            FilterVm!.FilteredCount == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    #endregion

    #region 视图模板

    private void DataTemplateRadio_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (settingViewModel is null || DataTemplateRadio.SelectedIndex < 0)
            return;

        var key = "Template" + DataTemplateRadio.SelectedIndex;
        Bookcase_GridView.ItemTemplateIndex = key;
        settingViewModel.AppConfig.General.MangasGridViewDataTemplateKey = key;
    }

    #endregion

    #region 排序

    private void SortButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = FilterVm;
        if (vm is null || sender is not ToggleButton { Tag: string tag })
            return;
        if (!Enum.TryParse<MangaSortMode>(tag, out var clicked) || clicked == MangaSortMode.None)
            return;

        // 点击循环：顺序 -> 逆序 -> 取消；切换到另一项时从顺序开始，且同一时间只有一项生效
        if (_sortMode != clicked)
        {
            _sortMode = clicked;
            _sortDescending = false;
        }
        else if (!_sortDescending)
        {
            _sortDescending = true;
        }
        else
        {
            _sortMode = MangaSortMode.None;
            _sortDescending = false;
        }

        vm.SortMode = _sortMode;
        vm.SortDescending = _sortDescending;
        UpdateSortButtonsUI();

        if (_sortMode == MangaSortMode.None)
            vm.RefreshDisplay();
        else
            vm.SortDisplay();

        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();
    }

    private void UpdateSortButtonsUI()
    {
        UpdateSortButton(SortByChapterCountButton, SortByChapterCountArrow, MangaSortMode.ChapterCount);
        UpdateSortButton(SortByFileSizeButton, SortByFileSizeArrow, MangaSortMode.FileSize);
        UpdateSortButton(SortByImageAmountButton, SortByImageAmountArrow, MangaSortMode.ImageAmount);
    }

    private void UpdateSortButton(
        ToggleButton button,
        FontIcon arrow,
        MangaSortMode mode
    )
    {
        bool active = _sortMode == mode;
        button.IsChecked = active;
        arrow.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (active)
            arrow.Glyph = _sortDescending ? "\uE70D" : "\uE70E";
    }

    #endregion
}