using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Client;

public partial class RemoteMangaViewModel(MangaAPIClient _client) : ObservableObject
{
    public ObservableCollection<Manga> Mangas { get; } = [];
    public ObservableCollection<MangasGroupDTO> Groups { get; } = [];

    [ObservableProperty] public partial int DisplayAmount { set; get; } = 5;
    public List<int> DisplayAmountOptions = [5, 10, 20];
    public int MaxPageIndex;

    [ObservableProperty] public partial MangasGroupDTO SelectedGroup { set; get; }

    async partial void OnDisplayAmountChanged(int value)
    {
        await UpdateSelectedGroupRandomManga();
    }

    // 切换分组的唯一刷新入口：一次批量请求同时拿到数量和随机列表
    async partial void OnSelectedGroupChanged(MangasGroupDTO value)
    {
        // Groups 重建时选中项会被清空，这里跳过
        if (value is null)
            return;
        await FillRandomMangas(value);
    }

    private void AddManga_SetCoverUri(Manga manga)
    {
        manga.CoverUri = _client.GetCoverUri(manga.Guid);
        Mangas.Add(manga);
    }


    /// <summary>
    /// 异步下载封面到MemoryStream，转换为base64字符串，赋值给manga.CoverUri，并将 manga 添加到 Mangas 集合中
    /// 在xaml中通过base64toimageconverter值转换器将base64字符串转换为ImageSource显示
    /// </summary>
    private async Task AddManga_DownloadBase64(Manga manga)
    {
        // 1. 下载到内存
        using MemoryStream? memoryStream = new();
        using var httpStream = await _client.GetCoverStreamAsync(manga.Guid);
        await httpStream.CopyToAsync(memoryStream);

        //2.转为 Base64 字符串（纯.NET 操作，无需 UI 线程）
        manga.CoverUri = Convert.ToBase64String(memoryStream.ToArray());
        ////直接用 Data URI 协议
        //manga.CoverUri = $"data:image/jpeg;base64,{Convert.ToBase64String(memoryStream.ToArray())}";
        Mangas.Add(manga);
    }

    /// <summary>
    /// 异步下载封面到本地临时文件，设置路径并将 manga 添加到 Mangas 集合中
    /// </summary>
    /// <param name="manga"></param>
    /// <returns></returns>
    [Obsolete("使用 AddManga_DownloadBase64，避免IO读写")]
    private async Task AddManga_File(Manga manga)
    {
        // 1. 异步创建临时文件
        var storageFile = await ApplicationData
            .Current.TemporaryFolder.CreateFileAsync(
                $"{manga.Guid}.jpg",
                CreationCollisionOption.ReplaceExisting
            )
            .AsTask()
            .ConfigureAwait(false); // 库代码/非UI逻辑建议加上，避免不必要的上下文切换

        // 2. 异步下载并写入文件
        using var stream = await storageFile.OpenStreamForWriteAsync().ConfigureAwait(false);
        using var httpStream = await _client.GetCoverStreamAsync(manga.Guid).ConfigureAwait(false);
        await httpStream.CopyToAsync(stream).ConfigureAwait(false);

        // 3. 回到 UI 线程更新属性和集合（Uno/WinUI 必须）
        // 如果此方法在 UI 线程调用，去掉 ConfigureAwait(false) 即可自动回到 UI 线程
        manga.CoverUri = storageFile.Path;
        Mangas.Add(manga);
    }

    public async Task GetGroups()
    {
        var folders = await _client.GetGroupsBasicAsync();
        Groups.Clear();
        if (folders is not null)
            foreach (var group in folders)
                Groups.Add(group);
    }

    public async Task SelectFirst()
    {
        var group = Groups.FirstOrDefault();
        if (group is not null) SelectedGroup = group;
    }

    public async Task OpenAsync(Manga manga)
    {
#if ANDROID
            // 大包可能下载很久，用一个宽松的总超时兜底，避免服务端掉线后界面永久挂住
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));

            // 直接下载到文件
            var storagefile = await ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                $"{manga.Name}.zip",
                Windows.Storage.CreationCollisionOption.ReplaceExisting
            );
            using var stream = await storagefile.OpenStreamForWriteAsync();
            using var file = await _client.GetMangaStreamAsync(manga.Guid, cts.Token);
            // 【关键优化】使用 8KB 的缓冲区进行流式拷贝，避免将整个大文件加载到内存中
            // 这样无论文件是 10MB 还是 1GB，内存占用始终保持在极低水平
            await file.CopyToAsync(stream, 8192, cts.Token);
            await stream.FlushAsync(cts.Token);
            AndroidOperation.Open(storagefile.Path);
#endif
    }

    [RelayCommand]
    public async Task Delete(Manga manga)
    {
        Mangas.Remove(manga);

        var a = await _client.DeleteAsync(manga.Guid);

        if (a.IsSuccessStatusCode) await UpdateMangaCountPageAmount(SelectedGroup);
        if (!Mangas.Any()) await UpdateSelectedGroupRandomManga();
    }

    public async Task UpdateMangaCount(MangasGroupDTO groupGuid)
    {
        groupGuid.Count = await _client.GetMangasCountAsync(groupGuid.Guid);
    }

    public async Task UpdateMangaCountPageAmount(MangasGroupDTO groupGuid)
    {
        await UpdateMangaCount(groupGuid);

        MaxPageIndex = (groupGuid.Count + DisplayAmount - 1) / DisplayAmount;
    }

    /// <summary>
    /// 获取指定group的指定起始索引的manga集合，并更新Mangas集合
    /// </summary>
    /// <param name="guid"></param>
    /// <param name="index"></param>
    /// <returns></returns>
    public async Task UpdateCollection(MangasGroupDTO guid, int index)
    {
        var mangas = await _client.GetSequenceMangasAsync(guid.Guid, index, DisplayAmount);
        Mangas.Clear();
        foreach (var m in mangas!) AddManga_SetCoverUri(m);
    }

    public async Task UpdateSelectedGroupRandomManga()
    {
        if (SelectedGroup is null) return;
        await FillRandomMangas(SelectedGroup);
    }

    /// <summary>最近一次随机刷新的取消源：新的刷新会取消旧请求，避免旧结果覆盖新列表</summary>
    private CancellationTokenSource? _fillCts;

    /// <summary>一次请求批量获取随机本子，并同步更新 group.Count 与 MaxPageIndex</summary>
    private async Task FillRandomMangas(MangasGroupDTO group)
    {
        _fillCts?.Cancel();
        using var cts = new CancellationTokenSource();
        _fillCts = cts;

        try
        {
            var result = await _client.GetRandomMangasAsync(group.Guid, DisplayAmount, cts.Token);
            if (result is null || cts.IsCancellationRequested)
                return;

            group.Count = result.Count;
            MaxPageIndex = (group.Count + DisplayAmount - 1) / DisplayAmount;

            Mangas.Clear();
            foreach (var manga in result.Mangas)
                AddManga_SetCoverUri(manga);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // 已有新的刷新接管，丢弃这次结果
        }
        catch (Exception ex)
        {
            // 网络/超时/分组不存在：保留当前列表，提示错误
            ShowErrorDebug.ShowErrorContentDialog($"加载分组「{group.Name}」失败：{ex.Message}");
        }
        finally
        {
            if (_fillCts == cts)
                _fillCts = null;
        }
    }

    // 3. 搜索/过滤方法
    [RelayCommand]
    public async Task SearchByTagAsync(string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
            return;
        Mangas.Clear();
        // 方式 B：重新从后端/数据库拉取（推荐，适合数据量大的情况）
        var result = _client.GetMangasByTagAsync(tagName);
        await foreach (var manga in result) AddManga_SetCoverUri(manga);
        //Mangas = new ObservableCollection<Manga>(result!);
    }
}