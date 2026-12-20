namespace UnoLibrary.Services;

public class MangaIO_WinAppSDK(CoverHelper coverHelper) : MangaIO
{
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

    /// <summary>
    /// 用 StorageFolder 删除目录。Windows 上会进回收站（比 Directory.Delete 直接删更友好），
    /// 且能绕开受限权限下 Win32 Directory.Delete 被挡的问题。
    /// </summary>
    protected override void DeleteFolderFromPath(string path)
    {
        StorageFolder
            .GetFolderFromPathAsync(path)
            .AsTask()
            .GetAwaiter()
            .GetResult()
            .DeleteAsync(StorageDeleteOption.Default)
            .AsTask()
            .GetAwaiter()
            .GetResult();
    }
}
