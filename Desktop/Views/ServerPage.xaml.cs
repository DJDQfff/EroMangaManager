using Server;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Desktop.Views;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class ServerPage : Page
{
    private ASPNETCoreServer ServerViewmodel { get; } = null!;

    public ServerPage(ASPNETCoreServer _serverViewmodel)
    {
        InitializeComponent();
        this.ServerViewmodel = _serverViewmodel;
    }

    private async void BtnStart_Click(object sender, RoutedEventArgs e)
    {
        if (!ServerViewmodel.IsRunning)
        {
            btnStart.IsEnabled = false;
            progressRing.Visibility = Visibility.Visible;
            txtStatus.Text = StringsExtension.ResourceLoader.GetString(
                nameof(StringsEnum.ServerStarting)
            );
            statusDot.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 180, 0));

            try
            {
                logListView.ItemsSource = ServerViewmodel.Logs;

                ServerViewmodel.CallCoverSetterSingleWork += async manga =>
                {
                    var tcs = new TaskCompletionSource();
                    var queued = this.DispatcherQueue.TryEnqueue(() =>
                    {
                        _ = App
                            .Services.GetRequiredService<CoverSetter>()
                            .SingleLoadWork(manga, true, true)
                            .ContinueWith(_ => tcs.TrySetResult());
                    });
                    // 调度队列已关闭（应用退出中）：直接放行，别让服务端请求或后台预热永久挂住
                    if (!queued)
                        tcs.TrySetResult();
                    await tcs.Task;
                };

                // 列表接口返回前只补展示信息（大小/章节/图片数），不生成封面
                ServerViewmodel.CallMangaInfoLoad += async manga =>
                {
                    var tcs = new TaskCompletionSource();
                    var queued = this.DispatcherQueue.TryEnqueue(() =>
                    {
                        _ = App
                            .Services.GetRequiredService<CoverSetter>()
                            .SingleLoadWork(manga, false, true)
                            .ContinueWith(_ => tcs.TrySetResult());
                    });
                    if (!queued)
                        tcs.TrySetResult();
                    await tcs.Task;
                };

                // 日志元素有两种：已经发出去的 Manga（显示成详情卡片）和 LogEntry（文字行）
                ServerViewmodel.AddLog += entry =>
                    this.DispatcherQueue.TryEnqueue(() => ServerViewmodel.Logs.Add(entry));

                ServerViewmodel.EventDeleteMang += async manga =>
                {
                    try
                    {
                        await ServerViewmodel.DeleteManga(manga);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                };

                ServerViewmodel.EventDeleteMang += async manga =>
                {
                    var result = this.DispatcherQueue.TryEnqueue(() =>
                        ServerViewmodel.RemoveManga(manga)
                    );

                    return result;
                };
                await ServerViewmodel.StartServer();

                this.DataContext = ServerViewmodel;

                ServerViewmodel.ValidatePort(12965);
              
                txtFullAddress.Text = ServerViewmodel.FullAddress;
                txtStatus.Text = StringsExtension.ResourceLoader.GetString(
                    nameof(StringsEnum.ServerRunning)
                );
                statusDot.Background = new SolidColorBrush(
                    Windows.UI.Color.FromArgb(255, 0, 200, 0)
                );
                btnStart.Content = StringsExtension.ResourceLoader.GetString(
                    nameof(StringsEnum.ServerStarted)
                );
            }
            catch (Exception ex)
            {
                txtStatus.Text = StringsExtension.ResourceLoader.GetString(
                    nameof(StringsEnum.ServerStartFailed)
                );
                statusDot.Background = new SolidColorBrush(
                    Windows.UI.Color.FromArgb(255, 255, 68, 68)
                );
                btnStart.IsEnabled = true;

                _ = new ContentDialog
                {
                    Title = StringsExtension.ResourceLoader.GetString(
                        nameof(StringsEnum.ServerStartFailed)
                    ),
                    Content = ex.Message,
                    CloseButtonText = StringsExtension.ResourceLoader.GetString(
                        nameof(StringsEnum.Confirm)
                    ),
                }.ShowAsync();
            }
            finally
            {
                progressRing.Visibility = Visibility.Collapsed;
            }
        }
    }
}