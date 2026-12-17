namespace Core.Models;

using Core.Algorithm;

/// <summary>
/// 根据 Chapter 的数据，动态生成图片流
/// 用于配合 <see cref="Chapter.Chapterimagekey"/> 使用，以前是在一起的，为序列化拆开。
/// </summary>
public class MangaStreamProvider
{
    /// <summary>
    /// 根据 Chapter 的数据，动态生成图片流
    /// </summary>
    public IEnumerable<Stream> GetStreams(Chapter chapter)
    {
        if (chapter?.Manga == null || chapter.Chapterimagekey == null)
            yield break;

        // 导出时把 key 中的数字左侧补零对齐后再排序，避免依赖原始添加顺序
        var keys = ExportKeyAligner.AlignAndSort(chapter.Chapterimagekey);

        // 文件夹：每个 key 就是一个图片文件的路径，直接开文件流
        // （Manga 是 closed 类型，不是文件夹就只能是压缩包，所以这里不用再判断一次）
        if (chapter.Manga is not ArchiveManga manga)
        {
            foreach (var str in keys)
                // FileStream 支持 Seek，PdfSharp 可以直接处理
                yield return new FileStream(str, FileMode.Open, FileAccess.Read);
            yield break;
        }

        // 压缩包：在循环外只打开一次，避免内存泄漏和重复IO
        // 条目名编码由 ArchiveManga 自己决定并缓存，这里不再重复探测
        var archive = manga.OpenArchive();

        try
        {
            foreach (var str in keys)
            {
                var entry = archive.Entries.SingleOrDefault(x => x.Key == str);

                if (entry is null)
                    yield break;

                yield return entry.OpenEntryStream();
            }
        }
        finally
        {
            // 注意：因为使用了 yield return，这里的 finally 会在枚举器被 Dispose 时执行
            // 确保压缩包在使用完毕后被正确关闭
            archive.Dispose();
        }
    }
}