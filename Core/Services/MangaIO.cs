using Core.Setting;

namespace Core.Services;

/// <summary>
/// manga的io操作
/// </summary>
public class MangaIO
{
    /// <summary>
    /// 高级属性加载
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public async Task LoadMangaInfo(Manga manga)
    {
        try
        {
            manga.FileSize = await Task.Run(() => CountFileSize(manga));
            manga.Chapters.Clear();
            var chapters = await Task.Run(() => LoadChapter(manga));
            foreach (var chapter in chapters) manga.Chapters.Add(chapter);
            manga.ImageAmount = await Task.Run(() => CountImageAmount(manga));
            //manga.ChapterAmount = await Task.Run(() => MangaIO.CountChapterAmount(manga));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"LoadMangaInfo failed for {manga.FilePath}: {ex}");
        }
    }

    /// <summary>
    /// 统计漫画文件大小，压缩包则获取文件大小，文件夹则统计内部图片大小
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public long CountFileSize(Manga manga) =>
        manga switch
        {
            // 文件夹：把内部所有文件的大小加起来
            FolderManga folder => Directory
                .EnumerateFiles(
                    folder.FilePath,
                    "*.*",
                    new EnumerationOptions { RecurseSubdirectories = true }
                )
                .Sum(x => new FileInfo(x).Length),

            // 压缩包：文件本身的大小就是全部内容
            ArchiveManga archive => new FileInfo(archive.FilePath).Length,

            // filestream 也可以获取length;
            //var rstr = new FileStream(manga.FilePath , FileMode.Open);
        };

    /// <summary>
    /// 从文件夹内加载封面文件
    /// </summary>
    /// <param name="folderPath"></param>
    /// <returns></returns>
    public string? LoadCoverFromInternalFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
            return null;
        var directoryinfo = new DirectoryInfo(folderPath)
            .EnumerateFiles("*.*", new EnumerationOptions { RecurseSubdirectories = true })
            .FirstOrDefault(x => SupportedType.ImageType.Contains(x.Extension));

        return directoryinfo?.FullName;
    }

    /// <summary>
    /// 漫画文件是否存在
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public bool Exists(Manga manga) =>
        manga switch
        {
            FolderManga => Directory.Exists(manga.FilePath),
            ArchiveManga => File.Exists(manga.FilePath),
        };

    /// <summary>
    /// 统计内部图片数量
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public int CountImageAmount(Manga manga) =>
        manga switch
        {
            FolderManga folder => CountImageInFolder(folder),
            ArchiveManga archive => CountImageInArchive(archive),
        };

    private static int CountImageInFolder(FolderManga manga) =>
        Directory
            .EnumerateFiles(
                manga.FilePath,
                "*.*",
                new EnumerationOptions { RecurseSubdirectories = true }
            )
            .Count(x => SupportedType.ImageType.Contains(Path.GetExtension(x).ToLower()));

    private static int CountImageInArchive(ArchiveManga manga)
    {
        // ✅ 安全写法：确保 Count 计算完毕后，archive 在同一作用域内确定释放
        using var archive = manga.OpenArchive();

        // 强制立即完成所有枚举，避免延迟求值导致的生命周期延长
        return archive
            .Entries.Where(x =>
                SupportedType.ImageType.Contains(
                    Path.GetExtension(x.Key) ?? string.Empty,
                    StringComparer.OrdinalIgnoreCase
                )
            )
            .Count();
    }

    /// <summary>
    /// 加载内部章节信息
    /// </summary>
    /// <param name="manga"></param>
    public IEnumerable<Chapter> LoadChapter(Manga manga) =>
        manga switch
        {
            FolderManga folder => LoadChapterFromFolder(folder),
            ArchiveManga archive => LoadChapterFromArchive(archive),
        };

    private static List<Chapter> LoadChapterFromFolder(FolderManga manga)
    {
        List<Chapter> chapters = [];
        var files = Directory
            .EnumerateFiles(manga.FilePath)
            .Where(x => SupportedType.ImageType.Contains(Path.GetExtension(x).ToLower()));
        if (files.Any())
        {
            var chapter = new Chapter(manga)
            {
                Chaptername = manga.Name,
                Chapterimagekey = [.. files],
            };
            chapters.Add(chapter);
        }

        var interfolders = Directory.EnumerateDirectories(
            manga.FilePath,
            "*",
            new EnumerationOptions { RecurseSubdirectories = true }
        );
        foreach (var folder in interfolders)
        {
            var folders = Directory
                .EnumerateFiles(folder)
                .Where(x => SupportedType.ImageType.Contains(Path.GetExtension(x).ToLower()));

            if (folders.Any())
            {
                var chapter = new Chapter(manga)
                {
                    Chaptername = folder,
                    Chapterimagekey = [.. folders],
                };
                chapters.Add(chapter);
            }
        }

        return chapters;
    }

    private static List<Chapter> LoadChapterFromArchive(ArchiveManga manga)
    {
        List<Chapter> chapters = [];

        var archive = manga.OpenArchive();
        try
        {
            var nonfolderentries = archive
                .Entries.Where(x => !x.IsDirectory)
                .Where(x =>
                    SupportedType.ImageType.Contains(
                        Path.GetExtension(x.Key) ?? string.Empty,
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                .Select(x => x.Key!)
                .ToList();

            var folderentries = archive
                .Entries.Where(x => x.IsDirectory)
                .Select(x => x.Key!)
                .OrderByDescending(x => x!.Length)
                .ToList();

            foreach (var folder in folderentries)
            {
                var items = nonfolderentries.Where(x => x.Contains(folder));
                if (items.Any())
                {
                    var chapter = new Chapter(manga)
                    {
                        Chaptername = folder,
                        Chapterimagekey = [.. items],
                    };
                    chapters.Add(chapter);
                    nonfolderentries = [.. nonfolderentries.Except(items)];
                }
            }

            // TOTO 这里没有验证：剩下的是否就是直接包含在根目录下的
            if (nonfolderentries.Count != 0)
            {
                var chapter = new Chapter(manga)
                {
                    Chaptername = manga.Name,
                    Chapterimagekey = [.. nonfolderentries],
                };
                chapters.Add(chapter);
            }
        }
        finally
        {
            archive.Dispose();
        }

        return chapters;
    }

    /// <summary>
    /// 计算manga中的章节数，此方法只统计数量，并无具体章节信息
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public int CountChapterAmount(Manga manga)
    {
        var count = manga switch
        {
            FolderManga folder => CountChapterInFolder(folder),
            ArchiveManga archive => CountChapterInArchive(archive),
        };

        if (count == 0) count = 1; // 如果图片直接存在压缩文件里或文件夹里面，count会为0
        return count;
    }

    private static int CountChapterInFolder(FolderManga manga) =>
        Directory
            .EnumerateDirectories(
                manga.FilePath,
                "*",
                new EnumerationOptions { RecurseSubdirectories = true }
            )
            .Count(folder =>
                SupportedType.ImageType.Any(imagetype =>
                    Directory
                        .EnumerateFiles(folder)
                        .Any(file =>
                            Path.GetExtension(file)
                                .Equals(imagetype, StringComparison.OrdinalIgnoreCase)
                        )
                )
            );

    private static int CountChapterInArchive(ArchiveManga manga)
    {
        using var archive = manga.OpenArchive();
        var folders = archive.Entries.Where(x => x.IsDirectory).ToList();
        for (var index = folders.Count - 1; index >= 0; index--)
        for (int index2 = index - 1; index2 >= 0; index2--)
        {
            var key1 = folders[index].Key;
            var key2 = folders[index2].Key;
            if (key1!.Contains(key2!))
            {
                folders.RemoveAt(index2);
                break;
            }

            if (key2!.Contains(key1!))
            {
                folders.RemoveAt(index);
                break;
            }
        }

        var files = archive.Entries.Where(x => !x.IsDirectory).ToList();
        return folders.Count(folder => files.Any(file => file.Key!.Contains(folder.Key!)));
    }

    // 不需要单独写一个rename方法
    /// <summary>
    /// 移动、重命名漫画。
    /// </summary>
    /// <remarks>
    /// 语义是「占住一个空名字」：目标已存在一律抛 <see cref="MangaNameConflictException"/>，绝不合并。
    /// 两个本子的内容混在一起，比操作失败糟糕得多。
    /// </remarks>
    /// <param name="manga"></param>
    /// <param name="targetfolder">目标文件夹</param>
    /// <param name="newname">新名字</param>
    /// <returns>新路径</returns>
    public virtual string MoveManga(Manga manga, string? targetfolder, string? newname)
    {
        targetfolder ??= manga.FolderPath; //这个路径并没有验证是否存在
        newname ??= manga.FileDisplayName;

        var newpath = BuildTargetPath(targetfolder, newname, manga.Extension);

        if (IsSamePath(manga.FilePath, newpath))
        {
            // 只有大小写不同时，直接 Move 会被系统当成原地不动，得借临时名两步走
            if (!IsSamePathExact(manga.FilePath, newpath)) RenameOnlyCase(manga, newpath);
            return newpath;
        }

        EnsureTargetAvailable(newpath);
        MovePath(manga, manga.FilePath, newpath);

        return newpath;
    }

    /// <summary>
    /// 拼出目标路径。后缀取自 <see cref="Manga.Extension"/>，文件夹为空字符串。
    /// </summary>
    protected static string BuildTargetPath(string targetfolder, string newname, string extension) =>
        Path.Combine(targetfolder, newname + extension);

    /// <summary>路径比较口径：Windows 不区分大小写，其他平台区分。</summary>
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>判断是否同一路径（按平台的大小写口径），用于识别「改名成自己」这种无意义操作。</summary>
    protected static bool IsSamePath(string pathA, string pathB) =>
        string.Equals(Normalize(pathA), Normalize(pathB), PathComparison);

    /// <summary>判断是否连大小写都完全一致的同一路径。</summary>
    protected static bool IsSamePathExact(string pathA, string pathB) =>
        string.Equals(Normalize(pathA), Normalize(pathB), StringComparison.Ordinal);

    /// <summary>
    /// 目标已存在就抛 <see cref="MangaNameConflictException"/>。
    /// 所有重命名/移动都必须先过这一关，否则会退化成「合并进别人的本子里」。
    /// </summary>
    protected static void EnsureTargetAvailable(string targetpath)
    {
        if (File.Exists(targetpath) || Directory.Exists(targetpath))
            throw new MangaNameConflictException(targetpath);
    }

    /// <summary>按本子形态选择移动方式。</summary>
    protected static void MovePath(Manga manga, string source, string target)
    {
        switch (manga)
        {
            case FolderManga:
                Directory.Move(source, target);
                break;

            case ArchiveManga:
                File.Move(source, target);
                break;
        }
    }

    /// <summary>
    /// 只改大小写。先挪到同目录的随机临时名，再挪到目标名；第二步失败则尽力还原，
    /// 避免在用户的库目录里留下一个 <c>~rmg_</c> 开头的临时条目。
    /// </summary>
    protected static void RenameOnlyCase(Manga manga, string newpath)
    {
        var source = manga.FilePath;
        var dir = Path.GetDirectoryName(source) ?? manga.FolderPath;
        var temp = Path.Combine(dir, "~rmg_" + Guid.NewGuid().ToString("N"));

        MovePath(manga, source, temp);
        try
        {
            MovePath(manga, temp, newpath);
        }
        catch
        {
            try
            {
                MovePath(manga, temp, source);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"大小写改名回滚失败，文件暂存于 {temp}：{ex.Message}");
            }

            throw;
        }
    }

    /// <summary>
    /// 异步获取指定漫画的封面文件路径。
    /// </summary>
    /// <remarks>可能执行 I/O 操作，应使用 await。实现可重写以提供具体的获取逻辑。</remarks>
    /// <param name="manga">要获取封面的 Manga 实例。不能为空。</param>
    /// <returns>包含封面文件路径或 URL 的字符串；若未找到封面则返回 null。</returns>
    public virtual async Task<string> GetCoverFile(Manga manga)
    {
        throw new NotImplementedException(
            "GetCoverFile 方法尚未实现。请在派生类中提供具体的封面获取逻辑。"
        );
    }

    /// <summary>
    /// 删除
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public virtual Task Delete(Manga manga)
    {
        switch (manga)
        {
            case FolderManga:
                Directory.Delete(manga.FilePath, true);
                break;

            case ArchiveManga:
                File.Delete(manga.FilePath);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 确保封面是否已加载。如果coveruri属性不以svg结尾，则判断未加载，设置封面。反之则跳过
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public async Task EnsureCoverSetted(Manga manga)
    {
        if (manga.CoverUri.EndsWith(".svg")) manga.CoverUri = await GetCoverFile(manga);
    }

    /// <summary>
    /// 判断漫画信息是否已加载。以filesize是否为0判断，为0则加载，反之跳过
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public async Task EnsureMangaInfoSetted(Manga manga)
    {
        if (manga.FileSize == 0) await LoadMangaInfo(manga);
    }
}