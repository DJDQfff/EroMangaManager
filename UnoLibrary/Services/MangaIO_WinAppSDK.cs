namespace UnoLibrary.Services;

/// <summary>
/// WinAppSDK 目标的 MangaIO 实现：删除交给 Windows.Storage，默认移入系统回收站。
/// TODO: Windows 上运行 net10.0-desktop（Skia）时 Uno 的 Storage 删除等价于直接删除；
/// 如果将来发布 Windows desktop 包，需要改用 Win32 IFileOperation 等方式实现回收站。
/// </summary>
public class MangaIO_WinAppSDK(CoverHelper coverHelper) : MangaIO
{
    public override bool SupportsTrash => true;

    public override async Task<string> GetCoverFile(Manga manga)
    {
        try
        {
            // 结合思路二的简洁性：用 switch 表达式直接路由
            var coverpath = manga switch
            {
                FolderManga folder => await Task.Run(() =>
                    LoadCoverFromInternalFolder(folder.FilePath)
                ),
                ArchiveManga archive => await coverHelper.TryCreatCoverFileAsync(archive, null),
            };

            // 结合思路一的防御性：如果是 null，直接返回默认封面，无需抛异常
            return coverpath ?? coverHelper.DefaultCoverUri;
        }
        catch (Exception exception)
        {
            // 发生任何异常（如文件损坏等），返回错误封面
            Debug.WriteLine(exception.Message);
            return coverHelper.ErrorCoverUri;
        }
    }

    public override async Task Delete(Manga manga)
    {
        switch (manga)
        {
            case FolderManga folder:
            {
                var storageFolder = await StorageFolder.GetFolderFromPathAsync(folder.FilePath);

                await storageFolder.DeleteAsync(StorageDeleteOption.Default);
            }
                break;

            case ArchiveManga archive:
            {
                var file = await StorageFile.GetFileFromPathAsync(archive.FilePath);
                await file.DeleteAsync();
            }
                break;
        }
    }
}
