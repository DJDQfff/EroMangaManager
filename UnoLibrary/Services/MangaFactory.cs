namespace UnoLibrary.Services;

/// <summary>
/// 基于该平台的实例创建方法
/// </summary>
public class MangaFactory(ObservableCollectionVM ViewModel, CoverHelper coverHelper)
{
    /// <summary>ViewModel初始化</summary>
    public void GetAllFolders(IEnumerable<string> storageFolders)
    {
        ViewModel.MangasGroups.Clear();

        foreach (var folder in storageFolders)
            //不存在则跳过
            if (Directory.Exists(folder))
            {
                MangasGroup mangasFolder = new(folder)
                {
                    Guid = System.Guid.NewGuid().ToString("N"),
                };
                ViewModel.MangasGroups.Add(mangasFolder);
            }
    }

    public async Task StartInitial()
    {
        while (true)
        {
            if (ViewModel.MangasGroups.Any(x => x.UpdateState == MangasGroupUpdateState.Busy)) return;

            var group = ViewModel.MangasGroups.FirstOrDefault(x => x.UpdateState == MangasGroupUpdateState.Ready);

            if (group is not null)
            {
                await InitialGroup2(group);

                continue;
            }

            break;
        }
    }

    /// <summary>
    /// 创建所有manga实例，但是不设置cover，filesize属性（丢到backgroundcoversetter里面后台执行）
    /// </summary>
    /// <param name="mangasFolder"></param>
    /// <returns></returns>
    public async Task InitialGroup2(MangasGroup mangasFolder)
    {
        if (!Directory.Exists(mangasFolder.FolderPath))
        {
            // 目录不在了也要把状态推进到 Over，否则 StartInitial 会一直重新派发这个组
            mangasFolder.UpdateState = MangasGroupUpdateState.Over;
            return;
        }

        mangasFolder.UpdateState = MangasGroupUpdateState.Busy;

        string coverUri = coverHelper.DefaultCoverUri;

        // 枚举 + 实例化整体丢到后台线程。
        // 必须在这里 ToList() 落地：LINQ 是延迟求值的，不落地的话真正的 new Manga 会跑回
        // await 之后的调用方线程（也就是 UI 线程），Task.Run 就白等了。
        var list = await Task.Run(() =>
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true };

            // 所有子文件作为 mangabook —— 从文件枚举出来的自然就是压缩包
            var mangas = Directory
                .EnumerateFiles(mangasFolder.FolderPath, "*", options)
                .Where(x =>
                    SupportedType.MangaType.Contains(
                        Path.GetExtension(x),
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                .Select(x =>
                    (Manga)
                        new ArchiveManga(x)
                        {
                            CoverUri = coverUri,
                            Guid = System.Guid.NewGuid().ToString("N"),
                        }
                )
                .ToList();

            // 所有子文件夹也各算一个 mangabook
            mangas.AddRange(
                Directory
                    .EnumerateDirectories(mangasFolder.FolderPath, "*", options)
                    .Select(x =>
                        (Manga)
                            new FolderManga(x)
                            {
                                CoverUri = coverUri,
                                Guid = Guid.NewGuid().ToString("N"),
                            }
                    )
            );

            return mangas;
        });

        mangasFolder.AddManga(list);
        mangasFolder.UpdateState = MangasGroupUpdateState.Over;
    }
}
