using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Core.ViewModels;

/// <summary>
/// 查找相同 manga 的新实现：Name 为主判定，先只实现强匹配。
/// </summary>
// TODO: 以下能力/缺陷已讨论但尚未实现，先记录在案：
// 1. “不同 Tag、Name 文本实际意义是同一个 Tag/名称”的关系识别不完善，例如：
//    同一作者使用不同 ID/笔名、简繁体差异、中日文翻译/译名、全半角/大小写/标点别名；
//    Tag 缺少类别语义（作者/翻译组/语言/分部/来源等），目前 Tag 仅按 Ordinal 完全相等匹配。
// 2. 弱名称匹配未实现：如 aaa 与 aaabbb、基名 vs 带副标题 aaa～bbb、包含/前缀关系等；
//    以及“弱名称匹配必须有 Tag 佐证”的策略。
// 3. 指定 Tag 类别作为辅助或筛选范围（原 Method3/Method4 思路）未实现；
//    同时需避免把翻译组、来源等不适合作为硬性条件的 Tag 拿来误筛同一 manga 的多版本。
// 4. Tag 传递合并会通过通用 Tag（如 DL版/中国翻訳）把不同作品连成同组；
//    同一 UniqueName 被 Tag 拆成多组时 Key 会重复，且未保存共享了哪个 Tag。
// 5. UniqueName 切片仍有误判风险：标题本身含 '-'/'~' 会被截断；中文数字分部（上/下/前篇/第1卷）未处理；
//    译名/多语言后缀、标题末尾标点等未统一；未覆盖半角片假名、Unicode NFC/NFD 等。
// 6. Tag 切分结果未逐项 Trim，可能带前后空格；Tag 大小写/空白差异会导致误筛。
// 7. 删除结果项时，组内只剩 1 项的分组不会自动移除；删除不会同步回 Source。
// 8. 封面加载异步事件未等待，IsWorking 结束不代表封面加载完成；异常未处理。
// 9. 旧 SameMangaSearchViewModel 及其 Method0~Method3_2、旧 FindSameManga 页面及其 DI 注册尚未清理/迁移。
// 10. 搜索中再次点击会复用已有 Source；若期间书库新增/删除 manga，本轮不会反映，需要后续做数据版本刷新。
// 11. 封面加载已串行化，但不会随搜索取消而中止，旧搜索结果对应的封面任务可能继续占用队列；
//     页面订阅的 EventAfterDeleteMangaSource 也未在卸载时解除。
// 12. 搜索异常（Channel 完成异常/读取异常）未捕获反馈到 UI；Source 为空或无重复结果时没有提示。
// 13. UniqueName 为空（如纯数字标题）的 manga 会被静默跳过；
//     大数据量时需先全量分桶才能产出第一组，首次结果延迟仍可能较长。
public partial class SameMangaSearchViewModel2 : ObservableObject
{
    private readonly SemaphoreSlim _searchGate = new(1, 1);
    private CancellationTokenSource? _currentSearchTokenSource;

    /// <summary>
    /// 待比较的 manga 集合（由页面从 ObservableCollectionVM.MangaList 设置）；SearchAsync 不会修改它。
    /// </summary>
    public List<Manga> Source { get; set; } = [];

    /// <summary>
    /// 重复项分组结果。
    /// </summary>
    public ObservableCollection<RepeatMangasGroup> RepeatPairs { get; } = [];

    /// <summary>重复组数量。</summary>
    public int Count => RepeatPairs.Count;

    /// <summary>当前所有分组中的 manga。</summary>
    public IEnumerable<Manga> AllElements
    {
        get
        {
            var list = new List<Manga>();
            foreach (var group in RepeatPairs)
                list.AddRange(group.Collections);
            return list;
        }
    }

    [ObservableProperty]
    public partial bool IsWorking { get; set; }

    /// <summary>新增结果项时触发。</summary>
    public event Action<Manga> AddToResult = delegate { };

    /// <summary>新增重复组时触发。</summary>
    public event Action<RepeatMangasGroup> AddGroup = delegate { };

    /// <summary>
    /// 取消当前正在执行的搜索。
    /// </summary>
    public void CancelSearch()
    {
        _currentSearchTokenSource?.Cancel();
    }

    /// <summary>
    /// 按 UniqueName 的强匹配分组；不修改 <see cref="Source"/>。
    /// 搜索在后台运行，每找到一个重复组就通过 Channel 交付到 UI 线程并更新结果。
    /// 若已有搜索在执行，会先取消旧搜索，等它退出后清空旧结果再开始新搜索。
    /// </summary>
    /// <param name="requireSameTag">为 true 时，只有共享至少一个 tag 的 manga 才会归入同一组。</param>
    public async Task SearchAsync(bool requireSameTag = false)
    {
        var newCts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _currentSearchTokenSource, newCts);
        previous?.Cancel();

        await _searchGate.WaitAsync();
        try
        {
            var token = newCts.Token;
            if (token.IsCancellationRequested)
                return;

            // 旧搜索已经完全退出，此时清空 UI 再开始新搜索不会出现跨轮次写入
            RepeatPairs.Clear();
            IsWorking = true;

            var source = Source;
            var channel = Channel.CreateBounded<RepeatMangasGroup>(
                new BoundedChannelOptions(1)
                {
                    SingleReader = true,
                    SingleWriter = true,
                    FullMode = BoundedChannelFullMode.Wait,
                }
            );

            var producer = Task.Run(
                async () =>
                {
                    try
                    {
                        foreach (var group in EnumerateGroups(source, requireSameTag, token))
                        {
                            token.ThrowIfCancellationRequested();
                            await channel.Writer.WriteAsync(group, token);
                        }

                        channel.Writer.TryComplete();
                    }
                    catch (OperationCanceledException)
                    {
                        channel.Writer.TryComplete();
                    }
                    catch (Exception ex)
                    {
                        channel.Writer.TryComplete(ex);
                    }
                },
                CancellationToken.None
            );

            try
            {
                await foreach (var group in channel.Reader.ReadAllAsync(token))
                {
                    if (token.IsCancellationRequested)
                        break;

                    RepeatPairs.Add(group);
                    AddGroup?.Invoke(group);
                    foreach (var manga in group.Collections)
                        AddToResult?.Invoke(manga);

                    // 让出 UI 线程，确保每个新组都能及时渲染、界面不卡死
                    await Task.Yield();
                }
            }
            catch (OperationCanceledException)
            {
                // 取消后由新的 SearchAsync 负责清空旧结果并开始新一轮
            }
            finally
            {
                try
                {
                    await producer;
                }
                catch (OperationCanceledException)
                {
                    // ignored
                }
            }
        }
        finally
        {
            _searchGate.Release();
            if (ReferenceEquals(_currentSearchTokenSource, newCts))
            {
                _currentSearchTokenSource = null;
                IsWorking = false;
            }

            newCts.Dispose();
        }
    }

    /// <summary>
    /// 删除一个项，并从结果分组中同步移除。
    /// </summary>
    public void DeleteStorageFileInRootObservable(Manga element)
    {
        for (int index = RepeatPairs.Count - 1; index >= 0; index--)
        {
            var group = RepeatPairs[index];
            var count = group.TryRemoveItem(element);
            if (count == 0)
                RepeatPairs.Remove(group);
        }
    }

    private static IEnumerable<RepeatMangasGroup> EnumerateGroups(
        IEnumerable<Manga> source,
        bool requireSameTag,
        CancellationToken token
    )
    {
        // 手动分桶而不是 LINQ GroupBy：GroupBy 在产出第一组前会先把整个 Source 跑完，
        // 且中途无法响应取消，会导致再次点击开始时旧搜索迟迟不退出而卡顿。
        var buckets = new Dictionary<string, List<Manga>>(StringComparer.Ordinal);
        var keysInOrder = new List<string>();
        foreach (var manga in source)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(manga.Name))
                continue;

            var uniqueName = ExtractUniqueName(manga.Name);
            if (uniqueName.Length == 0)
                continue;

            if (!buckets.TryGetValue(uniqueName, out var list))
            {
                list = [];
                buckets[uniqueName] = list;
                keysInOrder.Add(uniqueName);
            }

            list.Add(manga);
        }

        foreach (var uniqueName in keysInOrder)
        {
            token.ThrowIfCancellationRequested();
            var items = buckets[uniqueName];
            if (items.Count < 2)
                continue;

            if (!requireSameTag)
            {
                yield return CreateGroup(uniqueName, items);
                continue;
            }

            var parent = new int[items.Count];
            for (int index = 0; index < parent.Length; index++)
                parent[index] = index;

            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }

            void Union(int a, int b)
            {
                a = Find(a);
                b = Find(b);
                if (a != b)
                    parent[b] = a;
            }

            // TODO: 当前“相同 tag”按 Ordinal 完全相等匹配，且不区分 tag 的类别，
            // 存在错误筛选掉的风险，暂不在这里处理：
            // 1. 尚未考虑“同一作者可能使用不同 ID/写法”的情况，作者 tag 不相等时会把同一作者的作品筛掉；
            // 2. 不能简单按任意 tag 类别（如翻译组）做硬性匹配，同一 manga 可能有多个翻译版本；
            // 3. 某些无实际区分意义的 tag（如来源/语言/分部）若硬性要求相同也可能误筛；
            // 4. 通用 tag 可能通过传递合并把本不相关的 manga 串进同一组。
            // 后续需要先确定 tag 类别及别名/规范化规则，再改进这里的 Tag 佐证逻辑。
            var tagOwner = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int index = 0; index < items.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                foreach (var tag in items[index].Tags)
                {
                    if (string.IsNullOrWhiteSpace(tag))
                        continue;
                    if (tagOwner.TryGetValue(tag, out var first))
                        Union(index, first);
                    else
                        tagOwner[tag] = index;
                }
            }

            foreach (var component in Enumerable.Range(0, items.Count).GroupBy(Find))
            {
                var members = component.Select(index => items[index]).ToList();
                if (members.Count > 1)
                    yield return CreateGroup(uniqueName, members);
            }
        }
    }

    private static RepeatMangasGroup CreateGroup(string key, IEnumerable<Manga> mangas)
    {
        var group = new RepeatMangasGroup { Key = key };
        foreach (var manga in mangas)
            group.AddElement(manga);
        return group;
    }

    private static readonly char[] SubtitleSeparators = ['~', '〜', '-'];

    /// <summary>
    /// 从 Manga.Name（括号外文本）中切片提取用于比较的 UniqueName：
    /// 1. 全角转半角；
    /// 2. 截断副标题分隔符及其后的内容，如 "aaa～bbb" / "aaa-bbb" → "aaa"；
    /// 3. 去掉末尾的完整数字部分（包含小数/点号，如 "Episode 2.8" → "episode"），
    ///    如 "aaa 1" / "aaa1" / "aaa2" / "Cyberpunk 2077" → "aaa" / "aaa" / "aaa" / "cyberpunk"；
    /// 4. 折叠空白并忽略大小写，如 "AAA" → "aaa"。
    /// </summary>
    // TODO: 目前切片规则较简单：标题本身含 '-'/'~' 会被截断、中文数字分部（上/下/前篇）未处理、
    // 译名/多语言后缀、标题末尾标点等尚未识别；后续需要按实际数据继续调整切片规则。
    public static string ExtractUniqueName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;

        // 全角转半角，便于统一识别数字、点号和分隔符
        var widthNormalized = new StringBuilder(name!.Length);
        foreach (var raw in name)
        {
            char c = raw;
            if (c >= '\uFF01' && c <= '\uFF5E')
                c = (char)(c - 0xFEE0);
            else if (c == '\u3000')
                c = ' ';
            widthNormalized.Append(c);
        }

        var text = widthNormalized.ToString().Trim();

        // 切片：只在第一个副标题分隔符之前的部分作为 UniqueName
        var cutIndex = text.IndexOfAny(SubtitleSeparators);
        if (cutIndex >= 0)
            text = text[..cutIndex];

        // 直接把末尾的完整数字部分剥离（含数字之间的点号），不保留数字本身
        text = text.TrimEnd();
        int scan = text.Length;
        bool hasDigit = false;
        while (scan > 0)
        {
            char c = text[scan - 1];
            if (char.IsDigit(c))
            {
                hasDigit = true;
                scan--;
            }
            else if (c == '.' && scan >= 2 && char.IsDigit(text[scan - 2]))
            {
                scan--;
            }
            else
            {
                break;
            }
        }

        if (hasDigit)
        {
            int end = scan;
            while (end > 0 && char.IsWhiteSpace(text[end - 1]))
                end--;
            text = text[..end];
        }

        // 折叠空白、忽略大小写
        var result = new StringBuilder(text.Length);
        bool previousWasSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!previousWasSpace && result.Length > 0)
                    result.Append(' ');
                previousWasSpace = true;
                continue;
            }

            result.Append(char.ToLowerInvariant(c));
            previousWasSpace = false;
        }

        if (result.Length > 0 && result[^1] == ' ')
            result.Length--;

        return result.ToString();
    }
}
