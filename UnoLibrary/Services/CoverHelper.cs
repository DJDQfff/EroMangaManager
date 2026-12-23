using Core.Algorithm;

namespace UnoLibrary.Services;

/// <summary>
/// 封面帮助类
/// </summary>
public class CoverHelper
{
    private readonly SvgImageSource _imageSource;

    private readonly SvgImageSource _errorimageSource;

    private readonly StorageFolderHelper storageFolderHelper;

    public CoverHelper(StorageFolderHelper _storageFolderHelper)
    {
        _imageSource = new(new(DefaultCoverUri));
        _errorimageSource = new(new(ErrorCoverUri));
        storageFolderHelper = _storageFolderHelper;
    }

    /// <summary>
    /// 默认书籍封面路径
    /// </summary>
    public string DefaultCoverUri { get; } = "ms-appx:///Assets/Svg/book.svg";

    public string ErrorCoverUri { get; } = "ms-appx:///Assets/Svg/bookwrong.svg";

    /// <summary>
    /// 获取默认封面
    /// </summary>
    public SvgImageSource DefaultCoverImage => _imageSource;

    public SvgImageSource ErrorCoverImage => _errorimageSource;

    ///// <summary> 调用系统API，返回缩率图 </summary>
    ///// <param name="cover"> </param>
    ///// <returns> </returns>
    //public async Task<BitmapImage> GetCoverThumbnail_SystemAsync (StorageFile cover)
    //{
    //    BitmapImage bitmapImage = new();
    //    //thumbnailMode.picturemode有坑,缩略图不完整

    //    using var thumbnail = await cover.GetThumbnailAsync(ThumbnailMode.SingleItem , 80);

    //    IRandomAccessStream randomAccessStream = thumbnail.CloneStream();

    //    await bitmapImage.SetSourceAsync(randomAccessStream);

    //    return bitmapImage;
    //}

    /// <summary>
    /// 清除所有封面文件
    /// </summary>
    /// <returns></returns>
    public async Task ClearCovers()
    {
        StorageFolder storageFolder = await storageFolderHelper.GetChildTemporaryFolder(
            nameof(Covers)
        );
        var coverfolder = storageFolder.Path;
        Directory.Delete(coverfolder, true);
        await storageFolderHelper.EnsureTemporaryFolderChild_CoversAsync(Covers.ToString());
    }

    /// <summary> 尝试创建封面文件。 </summary>
    /// <returns> </returns>
    public async Task<string> TryCreatCoverFileAsync(
        ArchiveManga manga,
        FilteredImage[]? filteredImages
    )
    {
        var folder = await storageFolderHelper.GetChildTemporaryFolder(nameof(Covers));
        var coverfile = manga.FileDisplayName + ".jpg";

        var storageItem = await folder.TryGetItemAsync(coverfile);

        if (storageItem is null)
            return await CreatCoverFile_Origin_SharpCompress(manga, filteredImages)
                .ConfigureAwait(false);
        else
            // 命中缓存时，ValueTask 会将结果存在栈上的结构体中，零堆分配！
            return storageItem.Path;
    }

    /// <summary>
    /// 使用SharpCompress类库创建源图片设为封面
    /// </summary>
    /// <param name="manga">压缩包本子</param>
    /// <param name="filteredImages">要比较的数据</param>
    /// <returns></returns>
    public async Task<string> CreatCoverFile_Origin_SharpCompress(
        ArchiveManga manga,
        FilteredImage[]? filteredImages
    )
    {
        string path = null!;
        var coverfolder = await storageFolderHelper.GetChildTemporaryFolder(nameof(Covers));

        // 开包走 ArchiveManga 自己的入口，条目名编码由它决定（GBK 包才认得出图片名）
        using (var zipArchive = manga.OpenArchive())
        {
            // 压缩包内条目顺序由打包工具决定，不保证是文件名顺序；
            // 封面按设计意图取文件名自然排序后的第一个可用图片
            var entry = zipArchive
                .Entries.OrderBy(x => x.Key, NaturalStringComparer.Instance)
                .FirstOrDefault(x => x.EntryFilter(filteredImages));
            if (entry is not null)
            {
                path = Path.Combine(coverfolder.Path, manga.FileDisplayName + ".jpg");
                entry.WriteToFile(path);
            }
        }

        return path;
    }
}