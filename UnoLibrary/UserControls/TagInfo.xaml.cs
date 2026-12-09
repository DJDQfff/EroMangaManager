//https://go.microsoft.com/fwlink/?LinkId=234236 上介绍了“用户控件”项模板

namespace UnoLibrary.UserControls;

/// <summary>
/// 一堆Tag
/// </summary>
public sealed partial class TagInfo : UserControl
{
    public static readonly DependencyProperty TagNameProperty = DependencyProperty.Register(
        nameof(TagName),
        typeof(string),
        typeof(TagInfo),
        new PropertyMetadata(null)
    );

    /// <summary>
    /// 标签名
    /// </summary>
    public string? TagName
    {
        get => (string?)GetValue(TagNameProperty);
        set => SetValue(TagNameProperty, value);
    }

    public static readonly DependencyProperty TagValueProperty = DependencyProperty.Register(
        nameof(TagValue),
        typeof(string),
        typeof(TagInfo),
        new PropertyMetadata(null)
    );

    /// <summary>
    /// 标签值
    /// </summary>
    public string? TagValue
    {
        get => (string?)GetValue(TagValueProperty);
        set => SetValue(TagValueProperty, value);
    }

    /// <summary>
    /// 构造
    /// </summary>
    public TagInfo()
    {
        this.InitializeComponent();
    }
}