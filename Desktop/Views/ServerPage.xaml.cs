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

                ServerViewmodel.CallCoverSetterAppendWorks += async mangas =>
                {
                    var tcs = new TaskCompletionSource();
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        _ = App
                            .Services.GetRequiredService<CoverSetter>()
                            .MultiLoadWork(mangas, true, true)
                            .ContinueWith(_ => tcs.SetResult());
                    });
                    await tcs.Task;
                };

                ServerViewmodel.CallCoverSetterSingleWork += async manga =>
                {
                    var tcs = new TaskCompletionSource();
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        _ = App
                            .Services.GetRequiredService<CoverSetter>()
                            .SingleLoadWork(manga, true, true)
                            .ContinueWith(_ => tcs.SetResult());
                    });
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