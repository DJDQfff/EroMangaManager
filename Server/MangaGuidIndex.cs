using System.Collections.Specialized;
using System.ComponentModel;
using Core.Models;
using Core.ViewModels;

namespace Server;

/// <summary>
/// 服务端使用的 guid → 本子/分组 查找表，替代每次请求对整库 <c>Single(...)</c> 线性扫描。
/// </summary>
/// <remarks>
/// 与 <see cref="ObservableCollectionVM"/> 的内存集合保持同步：
/// <list type="bullet">
/// <item>构造时按当前集合全量建立（服务端可能在库加载完成后才被创建）；</item>
/// <item>分组增删/整体清空（重新扫描）由 <c>MangasGroups.CollectionChanged</c> 触发重建；</item>
/// <item>组内本子的增删由 <see cref="MangasGroup.Count"/> 的属性变更触发重建
/// （<see cref="MangasGroup.AddManga"/> / <see cref="MangasGroup.RemoveManga"/> 都会更新它）。</item>
/// </list>
/// 写入发生在 UI 线程，读取发生在请求线程，因此每次重建都构造新字典再整体替换引用，
/// 读取方只拿快照，不会看到“清空到一半”的中间状态。
/// </remarks>
internal sealed class MangaGuidIndex
{
    private readonly ObservableCollectionVM _collectionVM;
    private readonly HashSet<MangasGroup> _observedGroups = [];
    private readonly Lock _rebuildLock = new();

    private volatile Dictionary<string, Manga> _mangasByGuid = [];
    private volatile Dictionary<string, MangasGroup> _groupsByGuid = [];

    public MangaGuidIndex(ObservableCollectionVM collectionVM)
    {
        _collectionVM = collectionVM;
        Rebuild();
        collectionVM.MangasGroups.CollectionChanged += OnGroupsChanged;
    }

    /// <summary>按 guid 找本子，找不到返回 null（对应原来的 FirstOrDefault）</summary>
    public Manga? FindManga(string guid) =>
        _mangasByGuid.TryGetValue(guid, out var manga) ? manga : null;

    /// <summary>
    /// 按 guid 找本子，找不到抛 <see cref="KeyNotFoundException"/>。
    /// 对应原来的 <c>Single(...)</c>：请求不存在的 guid 依旧是 500，不悄悄变成 404。
    /// </summary>
    public Manga GetManga(string guid) => _mangasByGuid[guid];

    /// <summary>按 guid 找分组，找不到返回 null（对应原来的 FirstOrDefault）</summary>
    public MangasGroup? FindGroup(string guid) =>
        _groupsByGuid.TryGetValue(guid, out var group) ? group : null;

    private void OnGroupsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void OnGroupPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Count 是 Mangas 成员变化的唯一信号：AddManga / RemoveManga 都会重新赋值 Count
        if (e.PropertyName == nameof(MangasGroup.Count))
            Rebuild();
    }

    /// <summary>
    /// 以当前集合为准重建两张表，并同步对各分组的 Count 变更订阅。
    /// </summary>
    private void Rebuild()
    {
        lock (_rebuildLock)
        {
            var mangas = new Dictionary<string, Manga>(StringComparer.Ordinal);
            var groups = new Dictionary<string, MangasGroup>(StringComparer.Ordinal);

            foreach (var group in _collectionVM.MangasGroups)
            {
                groups[group.Guid] = group;
                foreach (var manga in group.Mangas)
                    mangas[manga.Guid] = manga;

                // 新加入集合的分组需要开始监听（旧分组已经监听过）
                if (_observedGroups.Add(group))
                    group.PropertyChanged += OnGroupPropertyChanged;
            }

            // 已从集合移除的分组不再需要监听
            foreach (var removed in _observedGroups.Where(g => !_collectionVM.MangasGroups.Contains(g)).ToArray())
            {
                removed.PropertyChanged -= OnGroupPropertyChanged;
                _observedGroups.Remove(removed);
            }

            _mangasByGuid = mangas;
            _groupsByGuid = groups;
        }
    }
}
