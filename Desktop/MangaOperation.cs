using Desktop.Views;

namespace Desktop;

public partial class MangaOperationViewModel(
    CoverHelper coverHelper,
    ClipboardHelper clipboardHelper,
    ObservableCollectionVM observableCollectionVm,
    ContentDialogCreater contentDialogCreater,
    MainPage mainPage,
    MangaIO mangaIO,
    SettingViewModel settingViewModel,
    INotifier notifier
)
{
    public MangaIO MangaIO => mangaIO;
    public ObservableCollectionVM ObservableCollectionVM => observableCollectionVm;
    public ICommand ClipboardHelperCopyCommand => clipboardHelper.CopyCommand;
    public ContentDialogCreater ContentDialogCreater => contentDialogCreater;
    public ObservableCollection<string> ExePaths => settingViewModel.ExePaths;
    public SvgImageSource ErrorImage => coverHelper.ErrorCoverImage;
    public ObservableCollection<MangasGroup> MangasGroups => observableCollectionVm.MangasGroups;


    [RelayCommand]
    public async Task NavigateSearchName(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        await mainPage.NavigateToPage<GlobalSearchPage>(text);
    }

    [RelayCommand]
    public async Task NavigateSearchTags(string text)
    {
        await mainPage.NavigateToPage<GlobalSearchPage>(new[] { text });
    }

    [RelayCommand]
    public void OpenWith((Manga, string?) tuple)
    {
        Manga manga = null!;
        string? way = settingViewModel.AppConfig.MangaOpenWay3.DefaultWay;

        if (tuple is (Manga m, string w))
        {
            manga = m;
            way = w;
        }
        else if (tuple is (Manga m1, null))
        {
            manga = m1;
        }

        Process? process = null;
        try
        {
            if (string.IsNullOrWhiteSpace(way))
                // 这里如果 FileLauncher 能返回 Process 最好，但如果是系统默认打开，通常拿不到
                FileLauncher.OpenWithSystemDefaultApp(manga.FilePath);
            else
                // 推荐给 FileLauncher.OpenWithSpecifiedApp 稍微改一下，让它返回 Process 对象
                process = FileLauncher.OpenWithSpecifiedAppAndReturn(way, manga.FilePath);
        }
        catch (Exception)
        {
            notifier.NotifyFailure(
                $"{manga.Name}\r{StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.OpenFailed))}"
            );
            return;
        }

        // --- 核心改造：统一在这里处理重载逻辑 ---
        if (process != null)
        {
            // 指定了程序：监听进程退出
            process.EnableRaisingEvents = true;
            process.Exited += async (s, e) =>
            {
                // 回到 UI 线程处理更新
                await OnExternalProcessExited(manga);
            };
        }
        else
        {
            // 系统默认打开（拿不到 Process）：启动后延时几秒自动重载一次
            // 因为系统默认程序不确定，无法监听退出，只能盲猜一个时间
            _ = Task.Delay(3000).ContinueWith(_ =>
            {
                // 确保在 UI 线程执行
                return OnExternalProcessExited(manga);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    // 统一处理重载和移除逻辑
    private async Task OnExternalProcessExited(Manga manga)
    {
        if (MangaIO.Exists(manga))
        {
            var path = await MangaIO.GetCoverFile(manga);
            await MangaIO.LoadMangaInfo(manga);

            // 这里注意：如果 Manga 实现了 INotifyPropertyChanged，直接赋值即可更新 UI
            await RunOnUIThreadAsync(() => manga.CoverUri = path);

            // 如果有必要，刷新 ObservableCollection 以触发 UI 更新
            // observableCollectionVm.PlaceInCorrectGroup(manga); 
        }
        else
        {
            // 删除集合项与触发事件必须在 UI 线程执行，
            // 否则 ListView 同步 ItemsSource 时会抛出“DependencyProperty 不能在非 UI 线程访问”
            await RunOnUIThreadAsync(() =>
            {
                observableCollectionVm.RemoveManga(manga);
                observableCollectionVm.InvokeEvent_AfterDeleteMnagaSource(manga);
            });
        }
    }

    /// <summary>
    /// 把 UI 相关操作切回 UI 线程执行；已在 UI 线程时直接执行。
    /// </summary>
    private async Task RunOnUIThreadAsync(Action action)
    {
        var dispatcherQueue = mainPage.DispatcherQueue;
        if (dispatcherQueue is null || dispatcherQueue.HasThreadAccess)
        {
            action();
            return;
        }

        var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (
            !dispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    action();
                    tcs.TrySetResult(null);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            })
        )
        {
            tcs.TrySetException(new InvalidOperationException("无法切换到 UI 线程执行操作。"));
        }

        await tcs.Task;
    }

    [RelayCommand]
    public async Task Delete(Manga manga)
    {
        try
        {
            var result = await contentDialogCreater.ConfirmDeleteSourceFileDialog(manga);
            if (result)
            {
                observableCollectionVm.RemoveManga(manga);
                observableCollectionVm.InvokeEvent_AfterDeleteMnagaSource(manga);
            }
        }
        catch (UnauthorizedAccessException)
        {
            notifier.NotifyAccessDenied(manga.Name);
        }
        catch (MangaNameConflictException ex)
        {
            notifier.NotifyError($"目标已存在，拒绝覆盖：{ex.TargetPath}");
        }
        catch (System.IO.IOException ex)
        {
            notifier.NotifyError(ex.Message);
        }
    }

    public async Task MoveManga(Manga manga, MangasGroup way)
    {
        try
        {
            string newpath = await Task.Run(() => mangaIO.MoveManga(manga, way.FolderPath, null));
            manga.FilePath = newpath;

            observableCollectionVm.PlaceInCorrectGroup(manga);
            observableCollectionVm.InvokeEvent_AfterMoveMnagaSource(manga);
        }
        catch (UnauthorizedAccessException)
        {
            notifier.NotifyAccessDenied(manga.Name);
        }
        catch (MangaNameConflictException ex)
        {
            notifier.NotifyError($"目标已存在，拒绝覆盖：{ex.TargetPath}");
        }
        catch (System.IO.IOException ex)
        {
            notifier.NotifyError(ex.Message);
        }
    }

    [RelayCommand]
    public void LocateMangaInFolder(Manga manga) => FileLauncher.LocateInFileManager(manga.FilePath);

    [RelayCommand]
    public async Task RenameManga(Manga manga)
    {
        await contentDialogCreater.RenameSourceFileInDialog(manga, mangaIO);
    }
}