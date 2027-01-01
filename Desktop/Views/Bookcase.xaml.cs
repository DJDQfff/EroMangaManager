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
            if (field is not null)
                field.DisplayMangas.CollectionChanged -= OnDisplayMangasChanged;
            field = value;
            if (field is not null)
                field.DisplayMangas.CollectionChanged += OnDisplayMangasChanged;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilterVm)));
        }
    }

    /// <summary>筛选加载过程中每加入一项就刷新提示/列表，并异步加载这一项的封面，保证边筛边显示。</summary>
    private void OnDisplayMangasChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_isPageLoading)
            return;

        UpdateHintVisibility();

        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null)
        {
            foreach (var item in e.NewItems)
                if (item is Manga manga)
                    QueueProgressiveCover(manga);
        }
    }

    private async void QueueProgressiveCover(Manga manga)
    {
        if (
            !string.IsNullOrWhiteSpace(manga.CoverUri)
            && !manga.CoverUri.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
        )
            return;

        if (!_progressiveCoverQueued.Add(manga))
            return;

        try
        {
            await _progressiveCoverGate.WaitAsync();
            try
            {
                await CoverSetter.SingleLoadWork(manga, true, false);
            }
            finally
            {
                _progressiveCoverGate.Release();
            }
        }
        catch
        {
            // 单项封面加载失败不影响筛选流程
        }
        finally
        {
            _progressiveCoverQueued.Remove(manga);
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

    /// <summary>页码框由后台同步时置位，避免把同步写入当成用户翻页</summary>
    private bool _syncingNumberBox;

    /// <summary>页面加载操作代际号，用于丢弃被后续操作取代的异步结果</summary>
    private int _pageOperationVersion;

    /// <summary>翻页请求代际号，用于丢弃被后续翻页/操作取代的等待结果</summary>
    private int _navigationVersion;

    /// <summary>是否正在动态筛选/翻页加载</summary>
    private bool _isPageLoading;

    /// <summary>筛选过程中已排队加载封面的本子，避免重复触发</summary>
    private readonly HashSet<Manga> _progressiveCoverQueued = [];

    /// <summary>限制筛选过程中封面提取的并发数</summary>
    private readonly SemaphoreSlim _progressiveCoverGate = new(2, 2);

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
        _filterFactory = filterFactory;

        // 同步视图模板单选项到当前配置（Template0 = 缩略图，Template1 = 标签）
        DataTemplateRadio.SelectedIndex =
            settingViewModel.AppConfig.General.MangasGridViewDataTemplateKey == "Template1" ? 1 : 0;

        // 每页数量按钮初始状态
        UpdatePageSizeButtonsUI();

        // 每次进入页面（含启动、从 Library 跳转回来）都对齐一次页面状态；离开页面时解除外部事件，避免页面泄漏
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ObservableCollectionVM.EventAfterDeleteMangaSource -= OnMangaRemovedFromSource;
        ObservableCollectionVM.EventAfterDeleteMangaSource += OnMangaRemovedFromSource;
        ObservableCollectionVM.EventAfterMoveMangaSource -= OnMangaRemovedFromSource;
        ObservableCollectionVM.EventAfterMoveMangaSource += OnMangaRemovedFromSource;
        ObservableCollectionVM.MangasGroups.CollectionChanged -= OnMangasGroupsChanged;
        ObservableCollectionVM.MangasGroups.CollectionChanged += OnMangasGroupsChanged;

        await SyncStateAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ObservableCollectionVM.EventAfterDeleteMangaSource -= OnMangaRemovedFromSource;
        ObservableCollectionVM.EventAfterMoveMangaSource -= OnMangaRemovedFromSource;
        ObservableCollectionVM.MangasGroups.CollectionChanged -= OnMangasGroupsChanged;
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

    /// <summary>切换到一个 group：建 VM、动态生成第 1 页、加载封面</summary>
    public async Task SwitchToGroup(MangasGroup group)
    {
        // 切换到新分组前先取消旧 VM 仍在进行的后台筛选
        FilterVm?.CancelPendingFilter();
        _currentGroup = group;

        var vm = _filterFactory.CreateForGroup(group);

        // 清空标签控件（新 VM 的 RequiredTags 是空的），并复位筛选面板，避免沿用上一个文件夹的旧条件
        //await TagTokenizingTextBox.ClearAsync();
        vm.RequiredTags.Clear();
        ResetFilterUI();
        TagTokenizingTextBox.Text = "";
        AvailableTagsForUI.Clear();
        // 初始：第 1 页，沿用当前每页数量与排序
        vm.PageSize = _pageSize;
        vm.SortMode = _sortMode;
        vm.SortDescending = _sortDescending;
        FilterVm = vm;
        UpdatePageSizeButtonsUI();

        int op = ++_pageOperationVersion;
        _navigationVersion++;
        _isPageLoading = true;
        UpdateHintVisibility();
        await vm.LoadFirstPageAsync();
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;

        _isPageLoading = false;
        UpdateHintVisibility();
        // 从 Library 跳转进来时不会经过 ComboBox，这里补一次选中同步
        SyncComboSelection(group);
        SyncNumberBox();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
    }

    /// <summary>删除/移动本子后：只移除当前页里的该项并修正页边界，不整页重载；若当时正在加载则重新加载当前筛选。</summary>
    private async void OnMangaRemovedFromSource(Manga manga)
    {
        var vm = FilterVm;
        if (vm is null)
            return;

        int op = ++_pageOperationVersion;
        _navigationVersion++;
        bool wasLoading = _isPageLoading;
        vm.HandleSourceRemoved(manga);

        if (!wasLoading)
        {
            _isPageLoading = false;
            UpdateHintVisibility();
            SyncNumberBox();
            return;
        }

        _isPageLoading = true;
        UpdateHintVisibility();
        await vm.LoadFirstPageAsync();
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;

        _isPageLoading = false;
        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();
        SyncNumberBox();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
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
        FilterVm?.CancelPendingFilter();
        _currentGroup = null;
        _isPageLoading = false;
        _navigationVersion++;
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
        if (vm is null)
            return;

        _navigationVersion++;

        // 正在筛选/翻页加载时：只更新页大小并立即按已发现的筛选结果补足/裁剪当前页，不重启进行中的筛选
        if (_isPageLoading)
        {
            await vm.ApplyPageSizeWhileFilteringAsync(pageSize);
            UpdateHintVisibility();
            SyncNumberBox();
            return;
        }

        int op = ++_pageOperationVersion;

        // 非加载状态下切换页大小：保留当前显示内容，不隐藏列表、不重置页码
        bool changed = vm.ChangePageSizeKeepContent(pageSize);
        if (!changed)
        {
            SyncNumberBox();
            return;
        }

        UpdateHintVisibility();
        SyncNumberBox();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
        UpdateHintVisibility();
    }

    private void SyncNumberBox()
    {
        _syncingNumberBox = true;
        try
        {
            numberbox.Value = FilterVm?.CurrentPage ?? 1;
        }
        finally
        {
            _syncingNumberBox = false;
        }
    }

    private async void Numberbox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncingNumberBox || FilterVm is null)
            return;

        var vm = FilterVm;
        int requested = (int)Math.Round(args.NewValue);
        if (requested < 1 || requested == vm.CurrentPage)
        {
            SyncNumberBox();
            return;
        }

        // 数字框显示的是当前页码，变化量由后台计算；不依赖总页数/最大值
        int delta = requested - vm.CurrentPage;

        // 全量筛选仍在后台进行时，允许在当前已发现的筛选结果内翻页；
        // 若下一页匹配项还没扫描出来，会等待后续匹配项出现或筛选结束。
        if (vm.IsFiltering)
        {
            int nav = ++_navigationVersion;
            bool movedDuringFilter = await vm.MovePageAsync(delta);
            if (nav != _navigationVersion || !ReferenceEquals(FilterVm, vm))
                return;

            if (movedDuringFilter)
            {
                Bookcase_GridView.ScrollToTop();
                UpdateHintVisibility();
            }
            SyncNumberBox();
            return;
        }

        int op = ++_pageOperationVersion;
        _navigationVersion++;
        bool moved = await vm.MovePageAsync(delta);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;

        if (moved)
        {
            Bookcase_GridView.ScrollToTop();
            UpdateHintVisibility();
            SyncNumberBox();

            await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
            if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
                return;
            vm.SortDisplay();
        }
        else
        {
            UpdateHintVisibility();
        }

        SyncNumberBox();
    }

    private void UpdatePageSizeButtonsUI()
    {
        PageSize20Button.IsChecked = _pageSize == 20;
        PageSize40Button.IsChecked = _pageSize == 40;
        PageSize60Button.IsChecked = _pageSize == 60;
    }

    #endregion

    #region 筛选按钮

    private async void ApplyFilter_Click(object sender, RoutedEventArgs e)
    {
        var vm = FilterVm;
        if (vm is null)
            return;

        CollectFilterFromUI(); // 把 UI 上的条件写进 FilterVm
        FilterFlyout.Hide();

        int op = ++_pageOperationVersion;
        _navigationVersion++;
        _isPageLoading = true;
        UpdateHintVisibility();
        await vm.LoadFirstPageAsync();
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;

        _isPageLoading = false;
        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();
        SyncNumberBox();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
    }

    private async void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        var vm = FilterVm;
        if (vm is null)
            return;

        // 清控件 → 清 VM.RequiredTags
        vm.RequiredTags.Clear();
        ResetFilterUI();
        TagTokenizingTextBox.Text = "";
        AvailableTagsForUI.Clear();
        vm.ClearFilter();

        int op = ++_pageOperationVersion;
        _navigationVersion++;
        _isPageLoading = true;
        UpdateHintVisibility();
        await vm.LoadFirstPageAsync();
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;

        _isPageLoading = false;
        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();
        SyncNumberBox();

        await CoverSetter.MultiLoadWork(vm.DisplayMangas, true, true);
        if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
            return;
        vm.SortDisplay();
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
        FilterVm.MinFileSize = ParseSizeMb(TxtSizeMin.Text);
        FilterVm.MaxFileSize = ParseSizeMb(TxtSizeMax.Text);

        FilterVm.FilterByChapterAmount = ChkChapter.IsChecked == true;
        FilterVm.MinChapterAmount = ParseChapterMin(TxtChapterMin.Text);
        FilterVm.MaxChapterAmount = ParseChapterMax(TxtChapterMax.Text);

        FilterVm.FileTypes.Clear();
        foreach (var cb in FilterTypePanel.Children.OfType<CheckBox>())
            if (cb.IsChecked == true && cb.Tag is string tag && !string.IsNullOrEmpty(tag))
                FilterVm.FileTypes.Add(tag);

        if (FilterVm.FileTypes.Count == 0) // 兜底：至少一个
        {
            FilterVm.FileTypes.Add("__folder__");
            FilterVm.FileTypes.Add("__archive__");
        }
    }

    /// <summary>解析大小输入（MB），非法/非正数按 0 处理，超大值按 long.MaxValue 处理避免溢出。</summary>
    private static long ParseSizeMb(string? text)
    {
        if (!long.TryParse(text?.Trim(), out var mb) || mb <= 0)
            return 0;
        const long bytesPerMb = 1024L * 1024L;
        if (mb > long.MaxValue / bytesPerMb)
            return long.MaxValue;
        return mb * bytesPerMb;
    }

    /// <summary>解析章节数下限；非法或小于 1 时按 1 处理。</summary>
    private static int ParseChapterMin(string? text) =>
        int.TryParse(text?.Trim(), out var value) ? Math.Max(1, value) : 1;

    /// <summary>解析章节数上限；非法或小于等于 0 时按 0（不限）处理。</summary>
    private static int ParseChapterMax(string? text) =>
        int.TryParse(text?.Trim(), out var value) && value > 0 ? value : 0;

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
        ChkArchive.IsChecked = true;
        // 标签控件由调用方负责清空
    }

    /// <summary>类型至少勾一个</summary>
    private void TypeCheckBox_Unchecked(object sender, RoutedEventArgs e)
    {
        if (ChkFolder.IsChecked != true && ChkArchive.IsChecked != true)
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

    /// <summary>
    /// TokenizingTextBox 会自动把新增/删除的 token 写入绑定的 ItemsSource（FilterVm.RequiredTags）。
    /// 这里不重复写回集合，筛选仅在点击“应用”时读取该集合，避免和控件内部同步互相触发。
    /// </summary>
    private void TagTokenBox_TokenItemChanged(TokenizingTextBox sender, object args)
    {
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
        // 顶部 ProgressRing 表示整个后台筛选是否仍在进行，与“正在加载...”文字独立
        bool filterActive = _isPageLoading || (FilterVm?.IsFiltering ?? false);
        FilterProgressRing.IsActive = filterActive;
        FilterProgressRing.Visibility = filterActive ? Visibility.Visible : Visibility.Collapsed;

        // 未选择文件夹：只隐藏漫画列表、显示空状态覆盖层。
        // CommandBar（含切换文件夹的 ComboBox）必须保持可见，否则用户无法选择文件夹。
        bool noFolderSelected = FilterVm is null;

        BookcaseCommandBar.Visibility = Visibility.Visible;
        Bookcase_EmptyOverlay.Visibility = noFolderSelected ? Visibility.Visible : Visibility.Collapsed;

        if (noFolderSelected)
        {
            Bookcase_GridView.Visibility = Visibility.Collapsed;
            Bookcase_HintTextBlock.Visibility = Visibility.Collapsed;
            return;
        }

        if (_isPageLoading)
        {
            if (FilterVm!.DisplayMangas.Count == 0)
            {
                Bookcase_GridView.Visibility = Visibility.Collapsed;
                Bookcase_HintTextBlock.Text = GetLocalizedText(StringsEnum.Loading);
                Bookcase_HintTextBlock.Visibility = Visibility.Visible;
            }
            else
            {
                // 已经筛选出部分结果，保持列表可见并继续动态追加
                Bookcase_GridView.Visibility = Visibility.Visible;
                Bookcase_HintTextBlock.Visibility = Visibility.Collapsed;
            }
            return;
        }

        Bookcase_GridView.Visibility = Visibility.Visible;
        Bookcase_HintTextBlock.Text = GetLocalizedText(StringsEnum.NoMatchResult);
        Bookcase_HintTextBlock.Visibility =
            FilterVm!.DisplayMangas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string GetLocalizedText(StringsEnum uid) =>
        StringsExtension.ResourceLoader.GetString(uid.ToString()) ?? uid.ToString();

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

    private async void SortButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = FilterVm;
        if (vm is null || sender is not ToggleButton { Tag: string tag })
            return;
        if (_isPageLoading)
        {
            UpdateSortButtonsUI();
            return;
        }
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
        {
            // 取消显示排序：按筛选结果顺序重新生成当前页（同步切片，不展示加载状态）
            int op = ++_pageOperationVersion;
            await vm.ReloadCurrentPageAsync();
            if (op != _pageOperationVersion || !ReferenceEquals(FilterVm, vm))
                return;
        }
        else
        {
            vm.SortDisplay();
        }

        Bookcase_GridView.ScrollToTop();
        UpdateHintVisibility();
        SyncNumberBox();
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