namespace Core.ViewModels;

/// <summary>
/// 阅读页面的ViewModel
/// </summary>
public class ReaderVM : IDisposable
{
    /// <summary>
    /// 现在是否在打开这个本子，如果是的话，这个为真，否则，为假。设置这个是因为加载所有图片很长，有时候图正在加载中，本子就关闭了，需要这个作为
    /// </summary>
    private volatile bool _IsClosing = false;

    /// <summary> </summary>
    public required Manga Manga { set; get; }

    /// <summary> 打开的文件流 </summary>
    private Stream Stream { set; get; }

    /// <summary> 压缩文件 </summary>
    private IArchive ZipArchive { set; get; }

    /// <summary>
    /// 压缩文件的所有entry
    /// </summary>
    public List<IArchiveEntry> AllEntries { set; get; }

    //private IArchiveEntry currentEntry;

    private readonly object _syncRoot = new();

    private bool _disposed;

    private readonly Queue<IArchiveEntry> entries = new();

    /// <summary>筛选过后的图片内容入口 </summary>
    public ObservableCollection<IArchiveEntry> FilteredArchiveImageEntries { set; get; } = [];

    /// <summary>
    /// 对应词典
    /// </summary>
    public Dictionary<IArchiveEntry, Stream> BitmapImagesDic { set; get; } = [];

    /// <summary>
    ///
    /// </summary>
    /// <param entrykey="_manga"></param>
    /// <param entrykey="storageFile"></param>
    public ReaderVM(Manga _manga)
    {
        Manga = _manga;

        Stream = new FileStream(Manga.FilePath, FileMode.Open, FileAccess.Read);

        try
        {
            // 压缩包走 ArchiveManga 自己的编码判断，否则 GBK 包在这里又是一片乱码
            ZipArchive = Manga is ArchiveManga archiveManga
                ? archiveManga.OpenArchive(Stream)
                : ArchiveFactory.OpenArchive(Stream);
            AllEntries = [.. ZipArchive.Entries];
        }
        catch
        {
            ZipArchive?.Dispose();
            Stream.Dispose();
            throw;
        }
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="stream"></param>
    public ReaderVM(Stream stream)
    {
        Stream = stream;
        try
        {
            ZipArchive = ArchiveFactory.OpenArchive(Stream);
            AllEntries = [.. ZipArchive.Entries];
        }
        catch
        {
            ZipArchive?.Dispose();
            Stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 显示指定entry，并添加到图片字典中, 如果返回null，则未能正常打开流
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    public Stream? GetOrAddShowedEntry(IArchiveEntry entry)
    {
        lock (_syncRoot)
        {
            if (_disposed) return null;

            try
            {
                if (!BitmapImagesDic.TryGetValue(entry, out var value))
                {
                    value = entry.OpenEntryStream();
                    BitmapImagesDic[entry] = value;
                }

                return value;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// 所有筛选过的entry一次性转化为图片
    /// </summary>
    /// <returns></returns>
    [Obsolete("一次加载所有图片，非常消耗性能，而且在加载完成前对集合进行操作容易出bug")]
    public void ShowFilteredBitmapImages()
    {
        foreach (IArchiveEntry entry in FilteredArchiveImageEntries)
        {
            if (_IsClosing) return;
            //Stream bitmapImage = entry.OpenEntryStream();
            _ = GetOrAddShowedEntry(entry);
        }
    }

    // <summary> 从压缩文件的所有entry中，筛选出符合条件的，传入null则为不进行筛选 </summary>
    //public void SelectEntries(FilteredImage[] filteredImages)
    //{
    //    List<string> entrykeys = SortEntriesByName(ZipArchive);

    //    foreach (string entrykey in entrykeys)
    //    {
    //        IArchiveEntry TempEntry = ZipArchive.Entries.Single(n => n.Key == entrykey);
    //        bool cansue = true;// TODO　懒得弄筛选功能 TempEntry.EntryFilter(filteredImages); // 放在这里可以

    //        if (cansue)
    //        {
    //            IArchiveEntry entry = ZipArchive.Entries.Single(n => n.Key == entrykey);
    //            FilteredArchiveImageEntries.Add(entry); // 异步操作不能放在这里，会占用线程
    //        }
    //    }

    // static List<string> SortEntriesByName (
    //     IArchive zipArchive ,
    //    Action<IEnumerable<string>>? sortFunc = null
    //)
    //{
    //    List<string> vs = [];

    //    foreach (var zipEntry in zipArchive.Entries)
    //    {
    //        var entryName = zipEntry.Key;
    //        vs.Add(entryName!);
    //    }

    //    if (sortFunc != null)
    //    {
    //        sortFunc(vs);
    //    }
    //    else
    //    {
    //        vs.Sort();
    //    }

    //    return vs;
    //}

    //}

    /// <summary> </summary>
    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;

            _disposed = true;
            _IsClosing = true;

            foreach (var stream in BitmapImagesDic.Values)
                TryDispose(stream);
            BitmapImagesDic.Clear();

            FilteredArchiveImageEntries?.Clear();

            TryDispose(ZipArchive);
            TryDispose(Stream);

            GC.SuppressFinalize(this);
        }
    }

    private static void TryDispose(IDisposable? disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch
        {
            // 单个资源释放失败不应阻断其余资源的释放
        }
    }
}