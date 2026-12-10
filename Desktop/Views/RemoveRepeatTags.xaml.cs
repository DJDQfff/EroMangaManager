// https://go.microsoft.com/fwlink/?LinkId=234238 上介绍了“空白页”项模板

using Desktop.UserControls;

namespace Desktop.Views;

/// <summary>
/// 不再使用，使用第2版
/// </summary>
public sealed partial class RemoveRepeatTags : Page
{
    /// <summary>正在改名的本子。失焦和回车都算提交，用来挡掉异步重入。</summary>
    private readonly HashSet<Manga> Renaming = [];

    private ObservableCollection<Manga> RepaetBooks { get; } = [];

    private static MangaIO MangaIO => App.Services.GetRequiredService<MangaIO>();

    private static INotifier Notifier => App.Services.GetRequiredService<INotifier>();

    /// <summary>
    ///
    /// </summary>
    public RemoveRepeatTags()
    {
        InitializeComponent();
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="e"></param>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        foreach (var book in App.Services.GetRequiredService<ObservableCollectionVM>().MangaList)
            if (book.Tags.Distinct().Count() < book.Tags.Length /*去重后变少了，存在重复内容*/)
                RepaetBooks.Add(book);
    }

    private void SingleMangaRename_New(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Parent: StackPanel stackpanel }) return;
        if (stackpanel.FindName("newnameBox") is TextBox control) _ = CommitNewNameAsync(control);
    }

    /// <summary>
    /// 输入框内容变化：只做校验和提示，绝不落盘。
    /// </summary>
    /// <remarks>
    /// 老实现直接在 TextChanged 里调 MoveManga，等于每敲一个字符就把磁盘上的文件改一次名；
    /// 而本页面两本书的名字差异恰恰只在重复 tag 上，中间态撞名几乎是必然的。
    /// </remarks>
    private void NewnameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { DataContext: Manga book, Text: string text } box) return;

        string? error = ValidateNewName(book, text);

        if (error is null)
        {
            box.ClearValue(Control.BorderBrushProperty);
            ToolTipService.SetToolTip(box, null);
        }
        else
        {
            box.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Red);
            ToolTipService.SetToolTip(box, error);
        }
    }

    /// <summary>回车提交。</summary>
    private void NewnameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        _ = CommitNewNameAsync(sender);
    }

    /// <summary>失焦提交：用户改完点到别处时就落盘一次。</summary>
    private void NewnameBox_LostFocus(object sender, RoutedEventArgs e) => _ = CommitNewNameAsync(sender);

    private async Task CommitNewNameAsync(object sender)
    {
        if (sender is not TextBox { DataContext: Manga book, Text: string text } box) return;

        if (!await TrySetNewNameAsync(book, text))
            // 失败就把输入框还原成磁盘上的真实名字，避免 UI 与磁盘长期不一致
            box.Text = book.FileDisplayName;
    }

    /// <summary>
    /// 校验新名字。返回 null 表示可以落盘，否则是给用户看的拒绝理由。
    /// </summary>
    private static string? ValidateNewName(Manga book, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.DontUseEmptyString));

        if (text.Any(c => Path.GetInvalidFileNameChars().Contains(c)))
            return StringsExtension.ResourceLoader.GetString(nameof(StringsEnum.ContainInvalaidChar));

        // Windows 会静默吞掉结尾的空格和句点，导致「看到的」和「落盘的」不是一个名字
        if (text != text.Trim() || text.EndsWith('.'))
            return "名字首尾不能有空格或句点";

        if (text.Length > 180)
            return "名字过长";

        if (IsReservedName(text))
            return "不能使用系统保留名（CON / PRN / AUX / NUL / COM1…）";

        string target = Path.Combine(book.FolderPath, text + book.Extension);

        // 完全相同，或 Windows 上仅大小写不同，都不是真正的改名：交给 MoveManga 自己判断。
        // 后者尤其不能走下面的 Exists 检查——Windows 不区分大小写，Exists 会指回自己。
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(target, book.FilePath, comparison))
            return null;

        if (File.Exists(target) || Directory.Exists(target))
            return "已存在同名文件，拒绝覆盖";

        return null;
    }

    /// <summary>Windows 保留设备名，用它做文件名会创建失败。</summary>
    private static bool IsReservedName(string text)
    {
        string name = text.Split('.')[0].Trim().ToUpperInvariant();

        if (name is "CON" or "PRN" or "AUX" or "NUL") return true;

        return name.Length == 4
            && name[3] is >= '1' and <= '9'
            && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal));
    }

    /// <summary>
    /// 真正改名。返回是否成功，失败原因已经通过通知提示给用户了。
    /// </summary>
    private async Task<bool> TrySetNewNameAsync(Manga book, string text)
    {
        string? error = ValidateNewName(book, text);
        if (error is not null)
        {
            Notifier.NotifyError(error);
            return false;
        }

        if (!Renaming.Add(book)) return false;

        try
        {
            // MoveManga 是同步 IO，大文件夹跨盘时能搬很久，不能占着 UI 线程
            string newpath = await Task.Run(() => MangaIO.MoveManga(book, null, text));
            book.FilePath = newpath; // 会连带重算 FileDisplayName / Name / Tags
            RemoveIfTagRepeat(book);
            return true;
        }
        catch (MangaNameConflictException ex)
        {
            Notifier.NotifyError($"目标已存在，拒绝覆盖：{ex.TargetPath}");
        }
        catch (UnauthorizedAccessException)
        {
            Notifier.NotifyAccessDenied(text);
        }
        catch (IOException ex)
        {
            // 目标被占用、磁盘故障、源目录丢失等
            Notifier.NotifyError(ex.Message);
        }
        catch (ArgumentException)
        {
            Notifier.NotifyError("名字不合法");
        }
        finally
        {
            Renaming.Remove(book);
        }

        return false;
    }

    private void RemoveIfTagRepeat(Manga book)
    {
        if (!(book.Tags.Distinct().Count() < book.Tags.Length) /*去重后变少了，存在重复内容*/) RepaetBooks.Remove(book);
    }

    private void Button_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Manga book }) RepaetBooks.Remove(book);
    }

    private void TagListOrder_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TagListOrder { DataContext: Manga manga } order) return;
        var items = BracketBasedStringParser.SplitByBrackets_KeepBracket(manga.FileDisplayName);
        order.Sources = items;
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        //var control = sender as UserControl;
        //var newnamebox = control.FindName("newnamebox");
    }
}
