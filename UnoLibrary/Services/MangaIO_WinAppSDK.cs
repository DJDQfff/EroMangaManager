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
                FolderManga folder => LoadCoverFromInternalFolder(folder.FilePath),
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
    /// 移动、重命名漫画。
    /// 文件夹：同盘用 Directory.Move（快）；跨盘逐文件搬（跨卷安全）。
    /// 目标已存在一律拒绝，不做合并。
    /// </summary>
    /// <param name="manga"></param>
    /// <param name="targetfolder">目标文件夹</param>
    /// <param name="newname">新名字</param>
    /// <returns>新路径</returns>
    public override string MoveManga(Manga manga, string? targetfolder, string? newname)
    {
        targetfolder ??= manga.FolderPath;
        newname ??= manga.FileDisplayName;

        var newpath = BuildTargetPath(targetfolder, newname, manga.Extension);

        if (IsSamePath(manga.FilePath, newpath))
        {
            // 只有大小写不同时，直接 Move 会被系统当成原地不动，得借临时名两步走
            if (!IsSamePathExact(manga.FilePath, newpath)) RenameOnlyCase(manga, newpath);
            return newpath;
        }

        // 关键：绝不「合并进已有目录」。名字被占用就该失败，让用户自己决定怎么处理
        EnsureTargetAvailable(newpath);

        Directory.CreateDirectory(targetfolder);

        if (manga is ArchiveManga)
        {
            MovePath(manga, manga.FilePath, newpath);
            return newpath;
        }

        var sourceRoot = manga.FilePath;
        var targetRoot = newpath;

        if (!Directory.Exists(sourceRoot))
            throw new DirectoryNotFoundException($"源目录不存在：{sourceRoot}");

        // 源与目标路径重叠 → 拒绝
        if (IsSubPath(sourceRoot, targetRoot) || IsSubPath(targetRoot, sourceRoot))
            throw new IOException("源路径与目标路径重叠");

        if (IsSameVolume(sourceRoot, targetRoot))
        {
            // 同盘 → 原子挪动
            Directory.Move(sourceRoot, targetRoot);
        }
        else
        {
            // 跨盘 → 逐文件搬到新建的空目录，搬完再删源目录
            Directory.CreateDirectory(targetRoot);
            try
            {
                MoveDirectoryByFiles(sourceRoot, targetRoot);
            }
            catch
            {
                // 中途失败要清掉残缺目标目录，否则重试会直接撞上「目标已存在」
                try
                {
                    DeleteFolderFromPath(targetRoot);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"清理残缺目标目录失败 {targetRoot}：{ex.Message}");
                }

                throw;
            }

            DeleteFolderFromPath(sourceRoot);
        }

        return newpath;
    }

    /// <summary>
    /// 用 StorageFolder 删除目录。Desktop 运行在受限制的权限下，
    /// Win32 的 Directory.Delete 有时会被挡下，这里沿用托管 API 的那条路。
    /// </summary>
    private static void DeleteFolderFromPath(string path)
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

    /// <summary>递归把 source 内的子目录和文件搬到已存在的 dest 下。跨卷安全。</summary>
    private static void MoveDirectoryByFiles(string source, string dest)
    {
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Move(file, Path.Combine(dest, Path.GetRelativePath(source, file)));
    }

    /// <summary>判断两个路径是否在同一卷（盘）上。</summary>
    private static bool IsSameVolume(string pathA, string pathB)
    {
        var rootA = Path.GetPathRoot(Path.GetFullPath(pathA));
        var rootB = Path.GetPathRoot(Path.GetFullPath(pathB));
        return string.Equals(rootA, rootB, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>判断 child 是否位于 parent 之下（含相等不算）。</summary>
    private static bool IsSubPath(string parent, string child)
    {
        var p =
            Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var c =
            Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }
}