using System.Text;
using Core.Services;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Core.Models;

/// <summary>
/// 打包成单个文件的压缩包形态的本子，例如 zip / 7z / rar / cbz。
/// </summary>
/// <remarks>
/// 没有叫 ZipManga，是因为它远不止 zip：凡是被 <see cref="Setting.SupportedType.MangaType"/>
/// 认作压缩包的，都归到这里，具体格式看 <see cref="Manga.Extension"/>。
/// </remarks>
public sealed class ArchiveManga : Manga
{
    private Encoding? _entryNameEncoding;

    private bool _entryNameEncodingResolved;

    /// <summary>
    /// 压缩包内「条目名 / 路径」的编码。需要覆盖时才赋值，<c>null</c> 表示交给压缩包自带的标记。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只影响 <c>IArchiveEntry.Key</c>，跟图片数据本身的编码无关。
    /// 本属性是整包级的，一个包里混着两种编码的条目时它表达不了。
    /// </para>
    /// <para>
    /// 未赋值时首次读取会探测一次（需要打开压缩包遍历条目），结果缓存在实例上，
    /// 同一实例只探测一次。自动探测本质是猜，猜错了就手工赋一个；赋 <c>null</c>
    /// 表示清掉手工值、回到自动探测。
    /// </para>
    /// <para>不参与序列化：远端拿不到本地文件，也就无从探测。</para>
    /// </remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    public Encoding? EntryNameEncoding
    {
        get
        {
            if (!_entryNameEncodingResolved)
            {
                _entryNameEncoding = ArchiveEncodingDetector.Detect(FilePath);
                _entryNameEncodingResolved = true;
            }

            return _entryNameEncoding;
        }
        set
        {
            _entryNameEncoding = value;
            _entryNameEncodingResolved = value is not null;
        }
    }

    /// <inheritdoc />
    /// <remarks>后缀直接取自路径，所以不参与序列化（FilePath 本身也不序列化）。</remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    public override string Extension => Path.GetExtension(FilePath).ToLowerInvariant();

    /// <summary>
    /// 供反序列化使用
    /// </summary>
    public ArchiveManga()
    {
    }

    /// <summary>
    /// 用压缩包路径初始化
    /// </summary>
    /// <param name="archivePath">压缩包路径</param>
    public ArchiveManga(string archivePath)
        : base(archivePath)
    {
    }

    /// <summary>
    /// 按本包需要的编码生成打开参数
    /// </summary>
    public ReaderOptions CreateReaderOptions()
    {
        var options = new ReaderOptions();
        var encoding = EntryNameEncoding;

        // 只有在需要覆盖时才动 ArchiveEncoding，否则保留包自带的 UTF-8 标志
        if (encoding is not null)
            options.ArchiveEncoding = new ArchiveEncoding { Default = encoding };

        return options;
    }

    /// <summary>
    /// 打开这个压缩包。编码判断、格式适配都收敛在这里，外部不要自己拼 <see cref="ReaderOptions"/>。
    /// </summary>
    public IArchive OpenArchive() => ArchiveFactory.OpenArchive(FilePath, CreateReaderOptions());

    /// <summary>
    /// 从已打开的文件流打开这个压缩包（调用方负责流的生命周期）
    /// </summary>
    /// <param name="stream">压缩包文件流</param>
    public IArchive OpenArchive(Stream stream) =>
        ArchiveFactory.OpenArchive(stream, CreateReaderOptions());
}
