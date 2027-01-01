using System.Text.Json.Serialization;
using Core.ViewModels;

namespace Core.Models;

/// <summary> 本子 </summary>
/// <remarks>
/// <para>
/// 闭合类型（closed）：只有两种形态 —— <see cref="FolderManga"/>（文件夹）和
/// <see cref="ArchiveManga"/>（压缩包等打包文件）。
/// </para>
/// <para>
/// 判断一个本子是文件夹还是压缩包时，直接对类型做模式匹配即可，
/// 例如 <c>manga switch { FolderManga => ..., ArchiveManga => ... }</c>。
/// 因为派生集合是封闭的，switch 不需要写 default；将来若新增第三种形态，
/// 编译器会用 CS8509 把所有漏改的 switch 点出来。
/// </para>
/// </remarks>
[JsonDerivedType(typeof(FolderManga), "folder")]
[JsonDerivedType(typeof(ArchiveManga), "archive")]
public closed partial class Manga : ObservableObject
{
    /// <summary>
    /// 文件后缀（带点，如 <c>".zip"</c>）。文件夹为空字符串。
    /// </summary>
    /// <remarks>仅用于拼路径和界面显示，不要再用它判断类型。</remarks>
    [JsonIgnore]
    public abstract string Extension { get; }

    /// <summary>
    ///
    /// </summary>
    public string Guid { get; set; } = string.Empty!;

    /// <summary>
    /// 封面文件路径
    /// </summary>
    /// <remarks>这个一定要有，不能为null，不然在Image控件加载图像时会异常导致程序闪退</remarks>
    [ObservableProperty]
    public partial string CoverUri { get; set; } = string.Empty!;

    /// <summary>
    /// 内里多少图像文件
    /// </summary>
    [ObservableProperty]
    public partial int ImageAmount { get; set; }

    /// <summary> 漫画文件路径 </summary>
    [ObservableProperty]
    [JsonIgnore]
    public partial string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// 轻量章节数。供筛选、排序和卡片显示使用，不保存每章图片列表；完整章节信息见 <see cref="Chapters"/>。
    /// </summary>
    [ObservableProperty]
    public partial int ChapterAmount { get; set; }

    /// <summary>
    /// 是否已加载轻量筛选元数据（文件大小、图片数、章节数等）。
    /// </summary>
    [JsonIgnore]
    public bool FilterMetadataLoaded { get; set; }

    /// <summary>
    /// 轻量章节名列表，仅章节名筛选需要时加载；完整章节信息见 <see cref="Chapters"/>。
    /// </summary>
    [JsonIgnore]
    public List<string>? ChapterNames { get; set; }

    /// <summary>
    /// 是否已加载完整章节信息（包含每章图片列表）。
    /// </summary>
    [JsonIgnore]
    public bool ChaptersLoaded { get; set; }

    /// <summary>
    /// 供反序列化与派生类使用
    /// </summary>
    protected Manga()
    {
    }

    /// <summary>
    /// 用路径初始化。是文件夹还是压缩包，由派生类决定
    /// </summary>
    /// <param name="filepath"></param>
    protected Manga(string filepath)
    {
        FilePath = filepath;
    }

    partial void OnFilePathChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        // 类型本身就是答案：老实现这里用 Directory.Exists + File.Exists 各探测一次，
        // 两万本书就是四万次系统调用，占整个加载耗时的一大半。
        bool isFolder = this is FolderManga;

        FileDisplayName = isFolder
            ? Path.GetFileName(value)
            : Path.GetFileNameWithoutExtension(value);

        // 一次扫描同时拿到 Name 和 Tags（老实现把整个文件名完整解析了两遍）
        var (outside, inside) = BracketBasedStringParser.Split(FileDisplayName);
        Name = string.Join(' ', outside);
        Tags = inside
            .SelectMany(x => x.Split(SameMangaSearchViewModel.Sperators))
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct()
            .ToArray();

        var dir = Path.GetDirectoryName(value);
        if (dir is not null)
        {
            FolderPath = dir; // ✅ 编译器通过流分析知道此处 dir 非空，无警告FolderPath = Path.GetDirectoryName(FilePath);
            FileFullName = Path.GetFileName(value);
        }
        else
        {
            throw new InvalidOperationException($"无法从文件路径提取目录名: '{FilePath}'");
        }
    }

    /// <summary> 漫画翻译后的名称 </summary>
    [ObservableProperty]
    public partial string TranslatedName { get; set; } = string.Empty;

    /// <summary> 文件Display名（不带扩展名） </summary>
    [ObservableProperty]
    [JsonIgnore]
    public partial string FileDisplayName { get; set; } = string.Empty;

    /// <summary> 漫画文件名（全名，带扩展名，不包含文件夹名） </summary>
    [ObservableProperty]
    [JsonIgnore]
    public partial string FileFullName { get; set; } = string.Empty;

    /// <summary>
    /// 获取漫画文件大小。单位：字节
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileSizeString))]
    public partial long FileSize { get; set; } = 0;

    /// <summary>
    /// 用于UI显示的文件大小字符串
    /// </summary>
    public string FileSizeString => FileSizeHelper.FormatFileSizeBinary(FileSize);

    /// <summary> 漫画文件所在文件夹路径 </summary>
    [ObservableProperty]
    [JsonIgnore]
    public partial string FolderPath { get; set; } = string.Empty;

    /// <summary> 本子名字。第一个括号外的内容（括号外内容可能有多个,也可能所有内容都在括号内） </summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary> 文件名中包含在括号的本子Tag </summary>
    [ObservableProperty]
    public partial string[] Tags { get; set; } = [];

    /// <summary>
    /// 内章节
    /// </summary>
    public ObservableCollection<Chapter> Chapters { get; set; } = [];
}