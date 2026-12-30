using Core.Interfaces;
using Tmds.DBus.Protocol;

namespace UnoLibrary.Services;

/// <summary>
/// Linux 桌面实现：按 freedesktop.org Desktop Notifications 规范，经会话 D-Bus 调用
/// org.freedesktop.Notifications.Notify，由桌面环境的通知守护进程负责显示。
/// </summary>
public class Notifier_Linux : INotifier
{
    private const string ServiceName = "org.freedesktop.Notifications";
    private const string ObjectPath = "/org/freedesktop/Notifications";
    private const string InterfaceName = "org.freedesktop.Notifications";
    private const string AppName = "EroMangaManager";

    // 通知守护进程不会自动放音，需通过 sound-name hint 指定 freedesktop 声音主题里的声音
    private const string SoundDefault = "message-new-instant";
    private const string SoundWarning = "dialog-warning";
    private const string SoundError = "dialog-error";
    private const string SoundComplete = "complete";

    private readonly DBusConnection _connection = new(
        new DBusConnectionOptions(DBusAddress.Session!) { AutoConnect = true }
    );

    public void Notify(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        _ = NotifyAsync(message, durationInSeconds, SoundDefault);
    }

    private async Task NotifyAsync(string message, int durationInSeconds, string soundName)
    {
        try
        {
            var buffer = BuildNotifyMessage(message, durationInSeconds, soundName);
            await _connection.CallMethodAsync(buffer);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private MessageBuffer BuildNotifyMessage(
        string message,
        int durationInSeconds,
        string soundName
    )
    {
        using var writer = _connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            ServiceName,
            ObjectPath,
            InterfaceName,
            "Notify",
            "susssasa{sv}i"
        );
        writer.WriteString(AppName);
        writer.WriteUInt32(0);
        writer.WriteString("");
        writer.WriteString(message);
        writer.WriteString("");
        writer.WriteArray(Array.Empty<string>());
        writer.WriteDictionary(
            new Dictionary<string, VariantValue>
            {
                ["sound-name"] = VariantValue.String(soundName),
            }
        );
        writer.WriteInt32(durationInSeconds * 1000);
        return writer.CreateMessage();
    }

    public void NotifyAccessDenied(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        var denied = StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.AccessDenied));
        _ = NotifyAsync($"🚫🔒{denied}：{message}🔒🚫", durationInSeconds, SoundWarning);
    }

    public void NotifyError(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        _ = NotifyAsync($"🚨❌{message}❌🚨", durationInSeconds, SoundError);
    }

    public void NotifyFailure(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        _ = NotifyAsync($"💥{message}💥", durationInSeconds, SoundError);
    }

    public void NotifyWorkDone(string message, int durationInSeconds = 5)
    {
        if (message == null)
            return;
        _ = NotifyAsync($"🎉🎉{message}🎉🎉", durationInSeconds, SoundComplete);
    }
}
