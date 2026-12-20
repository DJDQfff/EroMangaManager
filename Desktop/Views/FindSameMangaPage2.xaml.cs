namespace Desktop.Views;

/// <summary>
/// 使用 SameMangaSearchViewModel2 的查找相同漫画页面。
/// </summary>
public sealed partial class FindSameMangaPage2 : Page
{
    public SameMangaSearchViewModel2 ViewModel { get; } = new();

    public MangaOperationViewModel MangaOperationViewModel { get; }

    private readonly ObservableCollectionVM observableCollectionVM;

    private readonly SemaphoreSlim coverLoadGate = new(1, 1);

    public FindSameMangaPage2(
        ObservableCollectionVM observableCollectionVM,
        MangaOperationViewModel mangaOperationViewModel,
        CoverSetter coverSetter
    )
    {
        InitializeComponent();
        this.observableCollectionVM = observableCollectionVM;
        MangaOperationViewModel = mangaOperationViewModel;

        this.observableCollectionVM.EventAfterDeleteMangaSource +=
            ViewModel.DeleteStorageFileInRootObservable;

        ViewModel.AddGroup += async group =>
        {
            // 串行加载封面，避免大量重复组同时加载导致界面卡死、CPU 持续占用
            await coverLoadGate.WaitAsync();
            try
            {
                await coverSetter.MultiLoadWork(group.Collections, true, true);
            }
            finally
            {
                coverLoadGate.Release();
            }
        };
    }

    private async void Button_Click(object sender, RoutedEventArgs e)
    {
        // 搜索进行中再次点击时不重复遍历/复制整个书库，直接复用已有 Source，
        // 由 ViewModel 负责取消旧搜索并清空旧结果。
        if (!ViewModel.IsWorking || ViewModel.Source.Count == 0)
        {
            ViewModel.Source =
            [
                .. observableCollectionVM.MangaList.Where(x =>
                    !string.IsNullOrWhiteSpace(x.Name)
                ),
            ];
        }

        await ViewModel.SearchAsync(requireSameTagCheckBox.IsChecked == true);
    }
}
