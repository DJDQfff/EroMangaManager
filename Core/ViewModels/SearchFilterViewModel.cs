using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Core.Services;

namespace Core.ViewModels;

/// <summary>书柜列表排序字段</summary>
public enum MangaSortMode
{
    /// <summary>不排序，保持源顺序</summary>
    None,

    /// <summary>按章节数排序</summary>
    ChapterCount,

    /// <summary>按文件大小排序</summary>
    FileSize,

    /// <summary>按图片数量排序</summary>
    ImageAmount,
}

/// <summary>
/// 搜索 / 筛选 / 分页 统一 ViewModel。
///
/// 设计目的：
/// 1. 数据源通过 Func 提供，兼容"固定源"（MangasGroup）和"实时源"（全局集合）。
/// 2. 点击应用后按条件筛选整个 Source，结果保存到 _filtered；显示数量只决定从 _filtered 中取多少项/分页。
/// 3. 筛选条件按需读取文件轻量元数据（大小、图片数、章节数/章节名），不读取图片内容。
/// 4. DisplayMangas 始终只保存当前页切片；翻页与每页数量调整都基于 _filtered，不重新筛选。
/// 5. 删除/移动本子时同步从 _filtered 和 DisplayMangas 移除并修正页边界。
/// 6. FilterMangas / FilterMangasAsync：条件由参数传入，供外部调用方做流式过滤
///    （如 ASPNETCoreServer 的 /mangas/with_tag/{tag}）。
/// </summary>
public partial class SearchFilterViewModel(
    Func<IReadOnlyList<Manga>> sourceProvider,
    CoverSetter coverSetter,
    MangaIO mangaIO
) : ObservableObject
{
    /// <summary>当前源（每次访问重新取，保证实时性）</summary>
    public IReadOnlyList<Manga> Source => sourceProvider();

    /// <summary>是否正在进行全量筛选扫描</summary>
    public bool IsFiltering => _isFilterScanning;

    #region 筛选条件（UI 直接绑这里）

    /// <summary>名称关键字（匹配 Name / TranslatedName）</summary>
    [ObservableProperty]
    public partial string NameKeyword { get; set; } = "";

    /// <summary>必须包含的标签（全部命中）</summary>
    public ObservableCollection<string> RequiredTags { get; } = [];

    /// <summary>是否启用大小筛选</summary>
    [ObservableProperty]
    public partial bool FilterByFileSize { get; set; }

    [ObservableProperty] public partial long MinFileSize { get; set; }

    /// <summary>是否启用章节数筛选</summary>
    [ObservableProperty]
    public partial bool FilterByChapterAmount { get; set; }

    [ObservableProperty] public partial int MinChapterAmount { get; set; } = 1;

    /// <summary>0 表示不限</summary>
    [ObservableProperty]
    public partial int MaxChapterAmount { get; set; }

    /// <summary>0 表示不限</summary>
    [ObservableProperty]
    public partial long MaxFileSize { get; set; }

    /// <summary>文件类型（"__folder__" 表示文件夹，"__archive__" 表示 ArchiveManga；永远至少一个）</summary>
    public ObservableCollection<string> FileTypes { get; } = ["__folder__", "__archive__"];

    /// <summary>
    /// 无条件时是否显示全部。
    /// Bookcase = true；GlobalSearch = false（无条件返回空）。
    /// </summary>
    [ObservableProperty]
    public partial bool ShowAllWhenNoCondition { get; set; } = true;

    #endregion

    #region 筛选条件（UI 直接绑这里）

    /// <summary>是否启用章节名筛选</summary>
    [ObservableProperty]
    public partial bool FilterByChapterName { get; set; }

    /// <summary>章节名关键字（任一章节名包含即命中）</summary>
    [ObservableProperty]
    public partial string ChapterNameKeyword { get; set; } = "";

    #endregion

    #region 显示 / 分页

    [ObservableProperty] public partial int PageSize { get; set; } = 20;

    /// <summary>显示排序字段，None 表示保持源顺序（仅作用于当前显示页）</summary>
    [ObservableProperty]
    public partial MangaSortMode SortMode { get; set; } = MangaSortMode.None;

    /// <summary>是否逆序</summary>
    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    /// <summary>当前页（从 1 开始）。</summary>
    [ObservableProperty]
    public partial int CurrentPage { get; set; } = 1;

    /// <summary>UI 实际绑定：始终只包含当前页</summary>
    public ObservableCollection<Manga> DisplayMangas { get; } = [];

    /// <summary>可用标签（补全用，每次查询；量大再缓存）</summary>
    public IReadOnlyList<string> AvailableTags =>
    [
        .. Source
            .SelectMany(x => x.Tags)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t),
    ];

    /// <summary>完整筛选结果：筛选全部匹配项，不包含显示数量切片</summary>
    private List<Manga> _filtered = [];

    /// <summary>当前页第一项在 _filtered 中的索引；当前页为空时为 -1</summary>
    private int _pageStartIndex = -1;

    /// <summary>向后翻页时在 _filtered 中的起始位置</summary>
    private int _forwardCursor;

    private int _operationVersion;
    private CancellationTokenSource? _scanCts;
    private bool _isFilterScanning;
    private bool _progressiveAutoDisplay;
    private TaskCompletionSource<bool>? _pageWaitSignal;

    #endregion

    // =====================================================================
    // 以下为「供 UI 调用」的入口：
    // 读 VM 上的条件属性，筛选全部 Source 写入 _filtered，再按 PageSize 切页到 DisplayMangas。
    // Bookcase / GlobalSearch 的主流程走这里。
    // =====================================================================

    /// <summary>清空条件并回到第 1 页（不触发筛选，调用方随后调用 LoadFirstPageAsync）。</summary>
    public void ClearFilter()
    {
        NameKeyword = "";
        FilterByChapterName = false;
        ChapterNameKeyword = "";
        RequiredTags.Clear();
        FilterByFileSize = false;
        MinFileSize = 0;
        MaxFileSize = 0;
        FilterByChapterAmount = false;
        MinChapterAmount = 1;
        MaxChapterAmount = 0;
        FileTypes.Clear();
        FileTypes.Add("__folder__");
        FileTypes.Add("__archive__");

        CancelPendingFilter();
        _filtered.Clear();
        CurrentPage = 1;
        _pageStartIndex = -1;
        _forwardCursor = 0;
        DisplayMangas.Clear();
    }

    /// <summary>取消当前正在进行的后台筛选扫描（切换分组、关闭书架等场景调用）。</summary>
    public void CancelPendingFilter()
    {
        var cts = _scanCts;
        _scanCts = null;
        cts?.Cancel();
        _operationVersion++;
        _isFilterScanning = false;
        _progressiveAutoDisplay = false;
        PulsePageWait(false);
    }

    private void PulsePageWait(bool success)
    {
        var tcs = _pageWaitSignal;
        _pageWaitSignal = null;
        tcs?.TrySetResult(success);
    }

    /// <summary>按当前筛选条件筛选全部 Source，并显示第 1 页（按 PageSize 切取）。</summary>
    public async Task<bool> LoadFirstPageAsync()
    {
        var snapshot = CreateFilterSnapshot();
        var (cts, version) = BeginOperation();
        try
        {
            _filtered.Clear();
            DisplayMangas.Clear();
            CurrentPage = 1;
            _pageStartIndex = -1;
            _forwardCursor = 0;
            _isFilterScanning = true;
            _progressiveAutoDisplay = true;

            try
            {
                if (snapshot.NoCondition)
                {
                    if (snapshot.ShowAllWhenNoCondition)
                        _filtered.AddRange(Source);
                }
                else if (!snapshot.NeedsMetadata)
                {
                    var source = Source;
                    for (int i = 0; i < source.Count; i++)
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        var manga = source[i];
                        if (MatchesCheap(manga, snapshot))
                            _filtered.Add(manga);
                    }
                }
                else
                {
                    await CollectAllMatchesProgressiveAsync(snapshot, version, cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                if (version == _operationVersion)
                    _isFilterScanning = false;
                return false;
            }

            if (version != _operationVersion)
                return false;

            _isFilterScanning = false;
            FinalizeAfterScan();
            _progressiveAutoDisplay = false;
            PulsePageWait(true);
            return true;
        }
        finally
        {
            if (version == _operationVersion)
            {
                // 防止异常/取消路径留下“仍在筛选”标记，导致后续翻页一直等待
                _isFilterScanning = false;
                _progressiveAutoDisplay = false;
                PulsePageWait(false);
            }
            if (ReferenceEquals(_scanCts, cts))
                _scanCts = null;
            cts.Dispose();
        }
    }

    /// <summary>扫描结束后：保留用户在扫描期间翻到的页码，并补足/裁剪当前页。</summary>
    private void FinalizeAfterScan()
    {
        int pageSize = Math.Max(1, PageSize);

        if (_progressiveAutoDisplay || CurrentPage <= 1 || _pageStartIndex < 0)
        {
            int count = Math.Min(pageSize, _filtered.Count);
            ApplyFilteredSlice(0, count, 1);
            return;
        }

        int start = _pageStartIndex;
        int currentCount = Math.Min(pageSize, Math.Max(0, _filtered.Count - start));
        if (currentCount <= 0)
        {
            ApplyFilteredSlice(0, Math.Min(pageSize, _filtered.Count), 1);
            return;
        }

        ApplyFilteredSlice(start, currentCount, CurrentPage);
    }

    /// <summary>
    /// 按页码变化量翻页：delta &gt; 0 向后，delta &lt; 0 向前。
    /// 直接对已缓存的完整筛选结果切页，不重新筛选，忽略总页数/最大值。
    /// </summary>
    public async Task<bool> MovePageAsync(int delta)
    {
        if (delta == 0)
            return false;

        int version = _operationVersion;
        while (true)
        {
            if (TryMovePageCore(delta))
                return true;

            // 只有筛选仍在进行且是向后翻页时，才等待后续匹配项被发现
            if (delta <= 0 || !_isFilterScanning || version != _operationVersion)
                return false;

            var previous = _pageWaitSignal;
            previous?.TrySetResult(false);
            var tcs = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _pageWaitSignal = tcs;

            bool signaled;
            try
            {
                signaled = await tcs.Task;
            }
            catch
            {
                return false;
            }

            if (version != _operationVersion || !signaled)
                return false;
        }
    }

    private bool TryMovePageCore(int delta)
    {
        int pageSize = Math.Max(1, PageSize);
        if (delta > 0)
        {
            bool moved = false;
            int page = CurrentPage;
            int cursor = _forwardCursor;
            int lastStart = -1;
            int lastCount = 0;
            int lastCursor = cursor;

            for (int step = 0; step < delta; step++)
            {
                if (cursor >= _filtered.Count)
                    break;

                int count = Math.Min(pageSize, _filtered.Count - cursor);
                if (count <= 0)
                    break;

                lastStart = cursor;
                lastCount = count;
                cursor += count;
                lastCursor = cursor;
                page++;
                moved = true;
            }

            if (!moved)
                return false;

            if (_isFilterScanning)
                _progressiveAutoDisplay = false;
            ApplyFilteredSlice(lastStart, lastCount, page, lastCursor);
            return true;
        }
        else
        {
            bool moved = false;
            int page = CurrentPage;
            int start = _pageStartIndex;
            int lastNewStart = -1;
            int lastCount = 0;
            int lastForward = start;

            for (int step = 0; step < -delta; step++)
            {
                if (start <= 0)
                    break;

                int newStart = Math.Max(0, start - pageSize);
                int count = start - newStart;
                if (count <= 0)
                    break;

                lastForward = start;
                lastNewStart = newStart;
                lastCount = count;
                start = newStart;
                page = Math.Max(1, page - 1);
                moved = true;
            }

            if (!moved)
                return false;

            if (_isFilterScanning)
                _progressiveAutoDisplay = false;
            ApplyFilteredSlice(lastNewStart, lastCount, page, lastForward);
            return true;
        }
    }

    /// <summary>按筛选结果顺序重新生成当前页（用于取消显示排序后恢复默认页内顺序）。</summary>
    public Task<bool> ReloadCurrentPageAsync()
    {
        int pageSize = Math.Max(1, PageSize);

        if (CurrentPage <= 1 || _pageStartIndex < 0)
        {
            int count = Math.Min(pageSize, _filtered.Count);
            ApplyFilteredSlice(0, count, 1);
            return Task.FromResult(true);
        }

        int start = _pageStartIndex;
        int pageCount = start < _filtered.Count ? Math.Min(pageSize, _filtered.Count - start) : 0;
        if (pageCount <= 0)
        {
            int count = Math.Min(pageSize, _filtered.Count);
            ApplyFilteredSlice(0, count, 1);
            return Task.FromResult(true);
        }

        ApplyFilteredSlice(start, pageCount, CurrentPage);
        return Task.FromResult(true);
    }

    /// <summary>筛选加载过程中切换每页数量：立即按新数量补足/裁剪当前页，不重启筛选，也不等待扫描结束。</summary>
    public Task ApplyPageSizeWhileFilteringAsync(int newPageSize)
    {
        newPageSize = Math.Max(1, newPageSize);
        PulsePageWait(false);
        // 即使筛选刚结束/自动追加已关闭，也要立刻从已发现的筛选结果中补足/裁剪当前页
        ChangePageSizeKeepContent(newPageSize);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 切换每页数量并尽量保留当前已显示内容：
    /// - 变大：保留现有项，从完整筛选结果中继续取后续项补足到新数量；
    /// - 变小：无显示排序时直接裁剪尾部，有显示排序时按筛选结果顺序重建当前页后再由 UI 重新显示排序。
    /// 不重置当前页码，不清空当前页，不重新筛选。
    /// </summary>
    public bool ChangePageSizeKeepContent(int newPageSize)
    {
        newPageSize = Math.Max(1, newPageSize);
        if (newPageSize == PageSize)
        {
            // 防御性同步：即使页大小没变，也修复可能出现过的“页大小与当前显示数量不一致”状态
            return EnsureCurrentPageMatchesPageSize();
        }

        int oldPageSize = PageSize;
        PageSize = newPageSize;

        if (newPageSize > oldPageSize)
        {
            if (DisplayMangas.Count == 0)
                return true;

            int extraNeeded = newPageSize - DisplayMangas.Count;
            if (extraNeeded <= 0)
                return true;

            int take = Math.Min(extraNeeded, _filtered.Count - _forwardCursor);
            if (take > 0)
            {
                for (int i = 0; i < take; i++)
                    DisplayMangas.Add(_filtered[_forwardCursor + i]);
                _forwardCursor += take;
                if (_pageStartIndex < 0)
                    _pageStartIndex = _forwardCursor - take;
            }
            return true;
        }

        if (DisplayMangas.Count <= newPageSize)
            return true;

        if (SortMode == MangaSortMode.None)
        {
            while (DisplayMangas.Count > newPageSize)
                DisplayMangas.RemoveAt(DisplayMangas.Count - 1);
            RecalculatePageBoundsFromFiltered();
            return true;
        }

        int startIndex = _pageStartIndex >= 0 ? _pageStartIndex : 0;
        int count = Math.Min(newPageSize, Math.Max(0, _filtered.Count - startIndex));
        ApplyFilteredSlice(startIndex, count, CurrentPage);
        return true;
    }

    /// <summary>按当前 PageSize 和当前页起点校准 DisplayMangas 数量（不重新筛选）。</summary>
    private bool EnsureCurrentPageMatchesPageSize()
    {
        if (_pageStartIndex < 0 || _pageStartIndex >= _filtered.Count || _filtered.Count == 0)
            return false;

        int desiredCount = Math.Min(PageSize, _filtered.Count - _pageStartIndex);
        if (DisplayMangas.Count == desiredCount)
            return false;

        ApplyFilteredSlice(_pageStartIndex, desiredCount, CurrentPage);
        return true;
    }

    /// <summary>
    /// 源中删除/移动了一个本子：同步移除完整筛选结果和当前页中的该项，并修正页边界，不整页重载。
    /// </summary>
    public void HandleSourceRemoved(Manga manga)
    {
        CancelPendingFilter();

        int removedFilteredIndex = _filtered.IndexOf(manga);
        int oldPageStart = _pageStartIndex;
        bool wasDisplayed = DisplayMangas.Remove(manga);
        _filtered.Remove(manga);

        if (_filtered.Count == 0)
        {
            CurrentPage = 1;
            _pageStartIndex = -1;
            _forwardCursor = 0;
            DisplayMangas.Clear();
            return;
        }

        if (DisplayMangas.Count == 0)
        {
            int pageSize = Math.Max(1, PageSize);
            if (wasDisplayed && CurrentPage > 1)
            {
                int pivot = oldPageStart;
                if (removedFilteredIndex >= 0 && removedFilteredIndex < pivot)
                    pivot--;
                pivot = Math.Clamp(pivot, 0, _filtered.Count);
                if (pivot > 0)
                {
                    int start = Math.Max(0, pivot - pageSize);
                    int count = Math.Min(pageSize, pivot - start);
                    ApplyFilteredSlice(start, count, Math.Max(1, CurrentPage - 1), pivot);
                    return;
                }
            }

            ApplyFilteredSlice(0, Math.Min(pageSize, _filtered.Count), 1);
            return;
        }

        RecalculatePageBoundsFromFiltered();
    }

    /// <summary>对当前显示的 DisplayMangas 排序（原地 Move，不重新加载封面/信息）</summary>
    public void SortDisplay()
    {
        if (SortMode == MangaSortMode.None || DisplayMangas.Count <= 1)
            return;

        var sorted = SortMode switch
        {
            MangaSortMode.ChapterCount => (
                SortDescending
                    ? DisplayMangas.OrderByDescending(m => m.ChapterAmount)
                    : DisplayMangas.OrderBy(m => m.ChapterAmount)
            ).ToList(),
            MangaSortMode.FileSize => (
                SortDescending
                    ? DisplayMangas.OrderByDescending(m => m.FileSize)
                    : DisplayMangas.OrderBy(m => m.FileSize)
            ).ToList(),
            MangaSortMode.ImageAmount => (
                SortDescending
                    ? DisplayMangas.OrderByDescending(m => m.ImageAmount)
                    : DisplayMangas.OrderBy(m => m.ImageAmount)
            ).ToList(),
            _ => [.. DisplayMangas],
        };

        for (int target = 0; target < sorted.Count; target++)
        {
            int current = DisplayMangas.IndexOf(sorted[target]);
            if (current != target)
                DisplayMangas.Move(current, target);
        }
    }

    /// <summary>
    /// 应用筛选后生成第 1 页并逐条加载当前页封面/信息（GlobalSearch 使用）。
    /// </summary>
    public async Task SearchAsync()
    {
        if (!await LoadFirstPageAsync())
            return;

        int version = _operationVersion;
        foreach (var manga in DisplayMangas.ToArray())
        {
            if (version != _operationVersion)
                break;
            await coverSetter.SingleLoadWork(manga, true, true);
            await Task.Yield();
        }
    }

    /// <summary>同步版本</summary>
    public async Task Search()
    {
        if (!await LoadFirstPageAsync())
            return;
        await coverSetter.MultiLoadWork(DisplayMangas, true, true);
    }

    /// <summary>标签补全过滤（原 FiltTags）。AvailableTags 是只读计算属性，结果写入 target。</summary>
    public void FiltTags(string query, ObservableCollection<string> target)
    {
        target.Clear();
        foreach (var tag in AvailableTags.Except(RequiredTags))
            if (
                string.IsNullOrEmpty(query)
                || tag.Contains(query, StringComparison.OrdinalIgnoreCase)
            )
                target.Add(tag);
    }

    // =====================================================================
    // 筛选与分页实现
    // =====================================================================

    private (CancellationTokenSource Cts, int Version) BeginOperation()
    {
        var old = _scanCts;
        _scanCts = null;
        old?.Cancel();
        PulsePageWait(false);
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        int version = ++_operationVersion;
        return (cts, version);
    }

    private void ApplyFilteredSlice(
        int start,
        int count,
        int pageNumber,
        int? forwardCursor = null
    )
    {
        CurrentPage = pageNumber;
        _pageStartIndex = count > 0 ? start : -1;
        _forwardCursor = count > 0 ? (forwardCursor ?? start + count) : 0;

        int common = 0;
        int maxCommon = Math.Min(DisplayMangas.Count, count);
        while (
            common < maxCommon
            && start + common < _filtered.Count
            && ReferenceEquals(DisplayMangas[common], _filtered[start + common])
        )
            common++;

        if (common == DisplayMangas.Count && common <= count)
        {
            // 现有项正好是目标切片的前缀：增量追加尾部，避免清空重建
            for (int i = common; i < count; i++)
                DisplayMangas.Add(_filtered[start + i]);
            return;
        }

        if (common == count)
        {
            // 目标切片是现有项的前缀：裁掉尾部
            while (DisplayMangas.Count > count)
                DisplayMangas.RemoveAt(DisplayMangas.Count - 1);
            return;
        }

        DisplayMangas.Clear();
        for (int i = 0; i < count; i++)
            DisplayMangas.Add(_filtered[start + i]);
    }

    private void RecalculatePageBoundsFromFiltered()
    {
        if (DisplayMangas.Count == 0)
        {
            _pageStartIndex = -1;
            _forwardCursor = 0;
            return;
        }

        HashSet<Manga> displayed = [.. DisplayMangas];
        int min = int.MaxValue;
        int max = -1;
        for (int i = 0; i < _filtered.Count; i++)
        {
            if (!displayed.Contains(_filtered[i]))
                continue;
            if (i < min)
                min = i;
            max = i;
        }

        if (max < 0)
        {
            _pageStartIndex = -1;
            _forwardCursor = 0;
        }
        else
        {
            _pageStartIndex = min;
            _forwardCursor = max + 1;
        }
    }

    private const int MetadataBatchSize = 16;

    /// <summary>
    /// 筛选全部源；依赖文件元数据时每批读取后逐个匹配，匹配项立即加入完整结果，
    /// 前 PageSize 项同时增量加入 DisplayMangas，让界面边筛选边显示。
    /// </summary>
    private async Task CollectAllMatchesProgressiveAsync(
        FilterSnapshot snapshot,
        int version,
        CancellationToken ct
    )
    {
        var source = Source;
        int index = 0;

        while (index < source.Count)
        {
            ct.ThrowIfCancellationRequested();
            List<Manga> batch = new(MetadataBatchSize);
            while (index < source.Count && batch.Count < MetadataBatchSize)
            {
                ct.ThrowIfCancellationRequested();
                var manga = source[index++];
                if (MatchesCheap(manga, snapshot))
                    batch.Add(manga);
            }

            if (batch.Count == 0)
                continue;

            await PrefetchMetadataAsync(batch, snapshot, ct);
            ct.ThrowIfCancellationRequested();
            if (version != _operationVersion)
                return;

            await SyncProgressiveDisplayAsync(version, ct);
            if (version != _operationVersion)
                return;

            foreach (var manga in batch)
            {
                if (!MatchesMetadata(manga, snapshot))
                    continue;

                _filtered.Add(manga);
                await SyncProgressiveDisplayAsync(version, ct);
                if (version != _operationVersion)
                    return;
                PulsePageWait(true);
            }
        }
    }

    /// <summary>
    /// 筛选过程中保持 DisplayMangas 是 _filtered 的前 PageSize 项，并让出 UI 调度逐项刷新。
    /// 同时兼容加载中切换每页数量。
    /// </summary>
    private async Task SyncProgressiveDisplayAsync(int version, CancellationToken ct)
    {
        if (!_progressiveAutoDisplay)
            return;

        int pageSize = Math.Max(1, PageSize);
        while (DisplayMangas.Count > pageSize)
            DisplayMangas.RemoveAt(DisplayMangas.Count - 1);

        while (DisplayMangas.Count < pageSize && DisplayMangas.Count < _filtered.Count)
        {
            int nextIndex = DisplayMangas.Count;
            DisplayMangas.Add(_filtered[nextIndex]);
            // 必须在让出 UI 调度前更新页边界，否则此时用户翻页会用到旧游标
            _pageStartIndex = 0;
            _forwardCursor = nextIndex + 1;
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            if (version != _operationVersion)
                return;
        }

        _pageStartIndex = DisplayMangas.Count > 0 ? 0 : -1;
        _forwardCursor = DisplayMangas.Count;
    }

    private async Task PrefetchMetadataAsync(
        List<Manga> batch,
        FilterSnapshot snapshot,
        CancellationToken ct
    )
    {
        List<Task> tasks = [];
        foreach (var manga in batch)
        {
            if (
                manga.FilterMetadataLoaded
                && (!snapshot.NeedsChapterNames || manga.ChapterNames is not null)
            )
                continue;
            tasks.Add(mangaIO.EnsureFilterMetadata(manga, snapshot.NeedsChapterNames, ct));
        }

        if (tasks.Count > 0)
            await Task.WhenAll(tasks);
    }

    /// <summary>只执行不需要文件元数据的轻量条件。</summary>
    private static bool MatchesCheap(Manga manga, FilterSnapshot snapshot)
    {
        if (snapshot.NoCondition)
            return snapshot.ShowAllWhenNoCondition;

        if (!string.IsNullOrEmpty(snapshot.NameKeyword))
        {
            if (
                !manga.Name.Contains(snapshot.NameKeyword, StringComparison.OrdinalIgnoreCase)
                && !manga.TranslatedName.Contains(
                    snapshot.NameKeyword,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return false;
        }

        foreach (var tag in snapshot.RequiredTags)
        {
            if (!manga.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        if (snapshot.FilterTypes)
        {
            bool typeMatched =
                (snapshot.WantFolder && manga is FolderManga)
                || (snapshot.WantArchive && manga is ArchiveManga);
            if (!typeMatched)
                return false;
        }

        return true;
    }

    /// <summary>在轻量元数据已加载后执行依赖文件信息的条件。</summary>
    private static bool MatchesMetadata(Manga manga, FilterSnapshot snapshot)
    {
        if (!snapshot.NeedsMetadata)
            return true;

        if (snapshot.FilterByFileSize)
        {
            if (
                manga.FileSize < snapshot.MinFileSize
                || (snapshot.MaxFileSize > 0 && manga.FileSize > snapshot.MaxFileSize)
            )
                return false;
        }

        if (snapshot.FilterByChapterAmount)
        {
            if (
                manga.ChapterAmount < snapshot.MinChapterAmount
                || (
                    snapshot.MaxChapterAmount > 0
                    && manga.ChapterAmount > snapshot.MaxChapterAmount
                )
            )
                return false;
        }

        if (snapshot.NeedsChapterNames)
        {
            var names = manga.ChapterNames;
            if (
                names is null
                || !names.Any(name =>
                    name.Contains(snapshot.ChapterNameKeyword, StringComparison.OrdinalIgnoreCase)
                )
            )
                return false;
        }

        return true;
    }

    private FilterSnapshot CreateFilterSnapshot()
    {
        bool fileTypesIsDefault =
            FileTypes.Count == 2
            && FileTypes.Contains("__folder__")
            && FileTypes.Contains("__archive__");

        bool noCondition =
            string.IsNullOrWhiteSpace(NameKeyword)
            && RequiredTags.Count == 0
            && !FilterByFileSize
            && !FilterByChapterAmount
            && !FilterByChapterName
            && fileTypesIsDefault;

        return new FilterSnapshot
        {
            NoCondition = noCondition,
            ShowAllWhenNoCondition = ShowAllWhenNoCondition,
            NameKeyword = NameKeyword.Trim(),
            RequiredTags = [.. RequiredTags],
            FilterByChapterName = FilterByChapterName,
            ChapterNameKeyword = ChapterNameKeyword.Trim(),
            FilterByFileSize = FilterByFileSize,
            MinFileSize = MinFileSize,
            MaxFileSize = MaxFileSize,
            FilterByChapterAmount = FilterByChapterAmount,
            MinChapterAmount = Math.Max(1, MinChapterAmount),
            MaxChapterAmount = MaxChapterAmount,
            FilterTypes = FileTypes.Count > 0,
            WantFolder = FileTypes.Contains("__folder__"),
            WantArchive = FileTypes.Contains("__archive__"),
        };
    }

    private sealed class FilterSnapshot
    {
        public bool NoCondition { get; init; }
        public bool ShowAllWhenNoCondition { get; init; }
        public string NameKeyword { get; init; } = "";
        public string[] RequiredTags { get; init; } = [];
        public bool FilterByChapterName { get; init; }
        public string ChapterNameKeyword { get; init; } = "";
        public bool FilterByFileSize { get; init; }
        public long MinFileSize { get; init; }
        public long MaxFileSize { get; init; }
        public bool FilterByChapterAmount { get; init; }
        public int MinChapterAmount { get; init; }
        public int MaxChapterAmount { get; init; }
        public bool FilterTypes { get; init; }
        public bool WantFolder { get; init; }
        public bool WantArchive { get; init; }

        public bool NeedsChapterNames =>
            FilterByChapterName && !string.IsNullOrWhiteSpace(ChapterNameKeyword);

        public bool NeedsMetadata =>
            FilterByFileSize || FilterByChapterAmount || NeedsChapterNames;
    }

    // =====================================================================
    // 以下为「供外部调用」的入口：
    // 条件由参数传入，不读 VM 属性，不写 DisplayMangas。
    // 例如 ASPNETCoreServer 的流式接口。
    // =====================================================================

    #region 外部入口：流式过滤

    /// <summary>
    /// 同步过滤逻辑。条件由参数传入。
    /// 无条件时返回空（保持原 SearchMangaViewModel 的语义）。
    /// </summary>
    private IEnumerable<Manga> FilterMangas(string? name, IEnumerable<string> tags)
    {
        if (string.IsNullOrWhiteSpace(name) && (tags is null || !tags.Any()))
            return [];

        IEnumerable<Manga> q = Source;

        if (!string.IsNullOrWhiteSpace(name))
        {
            var kw = name.Trim();
            q = q.Where(m =>
                m.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || m.TranslatedName.Contains(kw, StringComparison.OrdinalIgnoreCase)
            );
        }

        if (tags is not null && tags.Any())
            q = q.Where(m =>
                tags.All(y => m.Tags.Any(t => t.Equals(y, StringComparison.OrdinalIgnoreCase)))
            );

        return q;
    }

    /// <summary>
    /// 异步流式过滤，支持取消。条件由参数传入，不读 VM 上的属性。
    /// 仅为同步过滤的异步封装
    /// </summary>
    public async IAsyncEnumerable<Manga> FilterMangasAsync(
        string? name,
        IEnumerable<string> tags,
        [EnumeratorCancellation] CancellationToken ct = default
    )
    {
        foreach (var manga in FilterMangas(name, tags))
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return manga;
        }
    }

    #endregion
}
