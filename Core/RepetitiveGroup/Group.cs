using System.Linq; // IGrouping
using System.Collections; // IEnumerator / IEnumerable

namespace Core.RepetitiveGroup;

/// <summary>
/// 按某条件分好的组
/// </summary>
/// <typeparam name="TKey">重复分组依据</typeparam>
/// <typeparam name="TElement">重复项</typeparam>
public class Group<TKey, TElement> : IGrouping<TKey, TElement>, IDisposable
{
    /// <summary>
    /// 重复项分组依据，
    /// </summary>
    public TKey Key { set; get; } = default!; // => files.Key;

    /// <summary>
    /// 重复项可观察集合
    /// </summary>
    public ObservableCollection<TElement> Collections { get; } = [];

    /// <summary>
    /// 初始化数据
    /// </summary>
    /// <param name="_files"></param>
    public void Initial(IGrouping<TKey, TElement> _files)
    {
        Key = _files.Key;
        foreach (var file in _files) Collections.Add(file);
    }

    /// <summary>
    /// 通过键初始化分组
    /// </summary>
    /// <param name="key">分组依据的键</param>
    public void Initial(TKey key)
    {
        Key = key;
    }

    /// <summary>
    /// 添加单个重复项到分组
    /// </summary>
    /// <param name="element">要添加的重复项</param>
    public void AddElement(TElement element)
    {
        Collections.Add(element);
    }

    /// <summary>
    /// 批量添加重复项到分组
    /// </summary>
    /// <param name="elements">要添加的重复项集合</param>
    public void AddElement(IEnumerable<TElement> elements)
    {
        foreach (var element in elements) Collections.Add(element);
    }

    /// <summary>
    /// 移除重复项中的某一个
    /// </summary>
    /// <returns>剩下的项的个数</returns>
    public int TryRemoveItem(TElement element)
    {
        _ = Collections.Remove(element);

        return Collections.Count;
    }

    /// <summary>
    /// 迭代器
    /// </summary>
    /// <returns></returns>
    public IEnumerator<TElement> GetEnumerator() => Collections.GetEnumerator();

    /// <summary>
    /// 非泛型迭代器：IGrouping 间接继承 <see cref="IEnumerable"/>，必须一并实现。
    /// 不能 throw：控件/绑定层把集合当作非泛型 IEnumerable 枚举时（例如把它包成
    /// IBindableIterable 之类的适配器），一旦抛异常就会让整组数据渲染失败，
    /// 表现就是界面上"什么都没出现"。
    /// </summary>
    IEnumerator IEnumerable.GetEnumerator() => Collections.GetEnumerator();

    /// <summary>
    /// 清空资源
    /// </summary>
    public void Dispose()
    {
        Collections.Clear();
        GC.SuppressFinalize(this);
    }
}