using System.Runtime.InteropServices;

using Core.Algorithm;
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
            manga.ChapterAmount = manga.Chapters.Count;
            manga.ChapterNames = [.. manga.Chapters.Select(x => x.Chaptername)];
            manga.FilterMetadataLoaded = true;
            manga.ChaptersLoaded = true;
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
        // 文件系统枚举顺序不保证按名称，封面按设计意图取相对路径自然排序后的第一个图片
        var directoryinfo = new DirectoryInfo(folderPath)
            .EnumerateFiles("*.*", new EnumerationOptions { RecurseSubdirectories = true })
            .Where(x => SupportedType.ImageType.Contains(x.Extension, StringComparer.OrdinalIgnoreCase))
            .OrderBy(x => Path.GetRelativePath(folderPath, x.FullName), NaturalStringComparer.Instance)
            .FirstOrDefault();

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
            .Where(x => SupportedType.ImageType.Contains(Path.GetExtension(x).ToLower()))
            .OrderBy(x => Path.GetFileName(x), NaturalStringComparer.Instance);
        if (files.Any())
        {
            var chapter = new Chapter(manga)
            {
                Chaptername = manga.Name,
                Chapterimagekey = [.. files],
            };
            chapters.Add(chapter);
        }

        var interfolders = Directory
            .EnumerateDirectories(
                manga.FilePath,
                "*",
                new EnumerationOptions { RecurseSubdirectories = true }
            )
            .OrderBy(x => x, NaturalStringComparer.Instance);
        foreach (var folder in interfolders)
        {
            var folders = Directory
                .EnumerateFiles(folder)
                .Where(x => SupportedType.ImageType.Contains(Path.GetExtension(x).ToLower()))
                .OrderBy(x => Path.GetFileName(x), NaturalStringComparer.Instance);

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
                .OrderBy(x => x, NaturalStringComparer.Instance)
                .ToList();

            var folderentries = archive
                .Entries.Where(x => x.IsDirectory)
                .Select(x => x.Key!)
                .OrderByDescending(x => x!.Length)
                .ThenBy(x => x, NaturalStringComparer.Instance)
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
    /// 计算manga中的章节数。只统计数量，不构建完整章节对象和图片列表。
    /// </summary>
    public int CountChapterAmount(Manga manga) =>
        ReadFilterMetadata(manga, CancellationToken.None).ChapterNames.Count;

    private readonly record struct MangaFilterMetadata(
        long FileSize,
        int ImageAmount,
        List<string> ChapterNames
    );

    /// <summary>
    /// 读取筛选/轻量显示需要的元数据：文件大小、图片数量、章节名列表。不读取图片内容。
    /// </summary>
    private static MangaFilterMetadata ReadFilterMetadata(Manga manga, CancellationToken ct) =>
        manga switch
        {
            FolderManga folder => ReadFolderFilterMetadata(folder, ct),
            ArchiveManga archive => ReadArchiveFilterMetadata(archive, ct),
        };

    private static MangaFilterMetadata ReadFolderFilterMetadata(
        FolderManga manga,
        CancellationToken ct
    )
    {
        string root = Path.GetFullPath(manga.FilePath);
        string rootTrimmed = Path.TrimEndingDirectorySeparator(root);
        long fileSize = 0;
        int imageAmount = 0;
        bool rootHasImages = false;
        HashSet<string> dirsWithImages = new(StringComparer.Ordinal);

        foreach (
            var file in Directory.EnumerateFiles(
                root,
                "*.*",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }
            )
        )
        {
            ct.ThrowIfCancellationRequested();
            fileSize += new FileInfo(file).Length;

            if (!SupportedType.ImageType.Contains(Path.GetExtension(file).ToLowerInvariant()))
                continue;

            imageAmount++;
            var dir = Path.GetDirectoryName(file) ?? root;
            if (string.Equals(Path.TrimEndingDirectorySeparator(dir), rootTrimmed, StringComparison.Ordinal))
                rootHasImages = true;
            else
                dirsWithImages.Add(dir);
        }

        List<string> chapterNames = new(1 + dirsWithImages.Count);
        // 与 LoadChapterFromFolder 保持一致：根目录图片算一个章节，其后每个直接含图片的子目录算一个章节
        if (rootHasImages)
            chapterNames.Add(manga.Name);
        chapterNames.AddRange(dirsWithImages.OrderBy(x => x, NaturalStringComparer.Instance));

        return new MangaFilterMetadata(fileSize, imageAmount, chapterNames);
    }

    private static MangaFilterMetadata ReadArchiveFilterMetadata(
        ArchiveManga manga,
        CancellationToken ct
    )
    {
        long fileSize = new FileInfo(manga.FilePath).Length;
        int imageAmount = 0;
        List<string> folderKeys = [];
        List<string> remainingImages = [];

        using (var archive = manga.OpenArchive())
        {
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var key = entry.Key ?? string.Empty;
                if (entry.IsDirectory)
                {
                    if (!string.IsNullOrEmpty(key))
                        folderKeys.Add(key);
                    continue;
                }

                if (
                    SupportedType.ImageType.Contains(
                        Path.GetExtension(key),
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                {
                    imageAmount++;
                    remainingImages.Add(key);
                }
            }
        }

        // 与 LoadChapterFromArchive 保持一致：优先按最深目录归章，剩下的图片算作根章节
        var folders = folderKeys
            .OrderByDescending(x => x.Length)
            .ThenBy(x => x, NaturalStringComparer.Instance)
            .ToList();
        List<string> chapterNames = [];
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            bool matched = false;
            for (int i = remainingImages.Count - 1; i >= 0; i--)
            {
                if (!remainingImages[i].Contains(folder))
                    continue;
                remainingImages.RemoveAt(i);
                matched = true;
            }
            if (matched)
                chapterNames.Add(folder);
        }
        if (remainingImages.Count > 0)
            chapterNames.Add(manga.Name);

        return new MangaFilterMetadata(fileSize, imageAmount, chapterNames);
    }

    /// <summary>
    /// 确保轻量筛选元数据已加载；不读取图片内容，也不加载完整 Chapters 图片列表。
    /// </summary>
    public async Task EnsureFilterMetadata(
        Manga manga,
        bool includeChapterNames,
        CancellationToken ct = default
    )
    {
        if (!manga.FilterMetadataLoaded)
        {
            try
            {
                var info = await Task.Run(() => ReadFilterMetadata(manga, ct), ct);
                manga.FileSize = info.FileSize;
                manga.ImageAmount = info.ImageAmount;
                manga.ChapterAmount = info.ChapterNames.Count;
                if (includeChapterNames)
                    manga.ChapterNames = info.ChapterNames;
                manga.FilterMetadataLoaded = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureFilterMetadata failed for {manga.FilePath}: {ex}");
                manga.FilterMetadataLoaded = true;
                if (includeChapterNames)
                    manga.ChapterNames ??= [];
            }
        }
        else if (includeChapterNames && manga.ChapterNames is null)
        {
            try
            {
                var info = await Task.Run(() => ReadFilterMetadata(manga, ct), ct);
                manga.ChapterNames = info.ChapterNames;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureChapterNames failed for {manga.FilePath}: {ex}");
                manga.ChapterNames = [];
            }
        }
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
    public string MoveManga(Manga manga, string? targetfolder, string? newname)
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
            // 跨盘 → 先逐文件复制到新建的空目录，复制完再删源目录
            Directory.CreateDirectory(targetRoot);
            try
            {
                CopyDirectoryByFiles(sourceRoot, targetRoot);
            }
            catch
            {
                // 中途失败要清掉残缺目标目录，否则重试会直接撞上「目标已存在」
                try
                {
                    Directory.Delete(targetRoot, recursive: true);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"清理残缺目标目录失败 {targetRoot}：{ex.Message}");
                }

                throw;
            }

            Directory.Delete(sourceRoot, recursive: true);
        }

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
    /// 递归把 source 内的子目录和文件复制到已存在的 dest 下。跨卷安全。
    /// 这里只用 Copy 不用 Move：Move 跨卷时会隐式删除源文件，源目录统一由调用方删除。
    /// </summary>
    private static void CopyDirectoryByFiles(string source, string dest)
    {
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(source, dir)));

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(source, file)));
    }

    /// <summary>判断两个路径是否在同一文件系统（卷）上。</summary>
    private static bool IsSameVolume(string pathA, string pathB)
    {
        var fullA = Path.GetFullPath(pathA);
        var fullB = Path.GetFullPath(pathB);

        // Windows：盘符根即卷，直接比较即可
        if (OperatingSystem.IsWindows())
        {
            return string.Equals(
                Path.GetPathRoot(fullA),
                Path.GetPathRoot(fullB),
                StringComparison.OrdinalIgnoreCase
            );
        }

        // Unix（Linux / macOS）：不同挂载点共享根 "/"，必须用 stat 的 st_dev（设备号）区分
        return GetDeviceId(fullA) == GetDeviceId(fullB);
    }

    /// <summary>取路径所在文件系统的设备号（st_dev）。</summary>
    private static ulong GetDeviceId(string path)
    {
        // 目标路径可能尚未创建（移动/重命名场景），向上回溯到最近的已存在祖先
        var existing = path;
        while (!File.Exists(existing) && !Directory.Exists(existing))
        {
            var parent = Path.GetDirectoryName(existing);
            if (string.IsNullOrEmpty(parent) || parent == existing)
                return 0;
            existing = parent;
        }

        var buf = Marshal.AllocHGlobal(512);
        try
        {
            if (stat(existing, buf) != 0)
                return 0;

            // st_dev 是 struct stat 的第一个字段：Linux 上 8 字节，macOS 上 4 字节
            return OperatingSystem.IsMacOS()
                ? (ulong)Marshal.ReadInt32(buf)
                : (ulong)Marshal.ReadInt64(buf);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int stat(string path, IntPtr buf);

    /// <summary>判断 child 是否位于 parent 之下（含相等不算）。</summary>
    private static bool IsSubPath(string parent, string child)
    {
        var p =
            Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var c =
            Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return c.StartsWith(p, PathComparison);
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
    /// 当前平台是否支持把文件移入系统回收站。
    /// </summary>
    public virtual bool SupportsTrash => false;

    /// <summary>
    /// 回收站不可用时缺少的本地依赖名；无法判断或依赖存在时返回 null。
    /// </summary>
    public virtual string? TrashMissingLibrary => null;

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
    /// 确保漫画完整章节信息已加载，未加载则读取（完整章节包含每章图片列表）。
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    public async Task EnsureMangaInfoSetted(Manga manga)
    {
        if (!manga.ChaptersLoaded) await LoadMangaInfo(manga);
    }
}