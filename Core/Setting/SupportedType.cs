namespace Core.Setting;

/// <summary>
/// 支持的格式
/// </summary>
public class SupportedType
{
    /// <summary>
    /// 压缩包后缀（带点）。只看压缩包；文件夹由目录枚举单独处理，不在这里。
    /// </summary>
    /// <remarks>
    /// 这个数组是拿 <see cref="Path.GetExtension(string)"/> 的结果去比的，所以每一项都必须带点，
    /// 否则永远匹配不上（写成 "cbr" 匹配不到 ".cbr"）。以前列表里还有个空字符串代表文件夹，
    /// 那会让「没有后缀的文件」（如 LICENSE）也被当成压缩包，已移除。
    /// </remarks>
    public static string[] MangaType => [".zip", ".7z", ".rar", ".cbz", ".cbr", ".cb7"];

    /// <summary>
    /// 内部支持的图片格式
    /// </summary>
    public static string[] ImageType => [".png", ".bmp", ".jpg", ".jpeg", ".webp"];
}