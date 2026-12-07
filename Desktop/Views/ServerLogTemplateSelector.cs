namespace Desktop.Views;

/// <summary>
/// 服务端日志列表的模板选择器。
/// <para>日志流里混着两种东西：</para>
/// <list type="bullet">
/// <item>已经发往客户端的 <see cref="Manga"/> —— 用“详情”模板（封面 + 名称 + 路径 + 大小/章节）</item>
/// <item><see cref="LogEntry"/> —— 连接、接口调用等文字信息，用文本行模板</item>
/// </list>
/// </summary>
public sealed partial class ServerLogTemplateSelector : DataTemplateSelector
{
    /// <summary>manga 条目模板（MangasGridView 的 Template2 副本）</summary>
    public DataTemplate MangaTemplate { get; set; } = null!;

    /// <summary>文字条目模板</summary>
    public DataTemplate TextTemplate { get; set; } = null!;

    protected override DataTemplate SelectTemplateCore(object item) =>
        item is Manga ? MangaTemplate : TextTemplate;

    protected override DataTemplate SelectTemplateCore(
        object item,
        DependencyObject container
    ) => SelectTemplateCore(item);
}
