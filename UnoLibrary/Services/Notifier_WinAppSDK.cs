using Core.Interfaces;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace UnoLibrary.Services;

/// <summary>
/// WinAppSDK 目标的通知器实现：交给 Windows 通知平台（AppNotificationManager）显示系统 Toast。
/// </summary>
public class Notifier_WinAppSDK : INotifier
{
    public void Notify(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        var appNotification = new AppNotificationBuilder().AddText(message).BuildNotification();
        AppNotificationManager.Default.Show(appNotification);
    }

    public void NotifyAccessDenied(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        var denied = StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.AccessDenied));
        Notify($"🚫🔒{denied}：{message}🔒🚫", durationInSeconds);
    }

    public void NotifyError(string message, int durationInSeconds = 5)
    {
        Notify($"🚨❌{message}❌🚨", durationInSeconds);
    }

    public void NotifyFailure(string message, int durationInSeconds = 5)
    {
        Notify($"💥{message}💥", durationInSeconds);
    }

    public void NotifyWorkDone(string message, int durationInSeconds = 5)
    {
        Notify($"🎉🎉{message}🎉🎉", durationInSeconds);
    }
}
