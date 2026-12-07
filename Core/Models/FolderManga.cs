namespace Core.Models;

/// <summary>
/// 文件夹形态的本子：整卷就是一个目录，图片在目录（及其子目录）里。
/// </summary>
public sealed class FolderManga : Manga
{
    /// <inheritdoc />
    /// <remarks>文件夹没有后缀，恒为空字符串。</remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    public override string Extension => string.Empty;

    /// <summary>
    /// 供反序列化使用
    /// </summary>
    public FolderManga()
    {
    }

    /// <summary>
    /// 用文件夹路径初始化
    /// </summary>
    /// <param name="folderPath">文件夹路径</param>
    public FolderManga(string folderPath)
        : base(folderPath)
    {
    }
}
