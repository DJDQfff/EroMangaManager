using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Core.Services;

/// <summary>
/// 探测压缩包内「条目名 / 路径」用的是哪种编码。
/// </summary>
/// <remarks>
/// <para>
/// 只在需要覆盖时才返回具体编码；返回 <c>null</c> 表示不必干预，交给压缩包自带的标记决定。
/// 这覆盖两种情况：名字本来就是合法 UTF-8；格式本身就用 Unicode 存名字
/// （7z 内部是 UTF-16，RAR 带 Unicode 标志位）——这两种强塞 <c>Default</c> 没有意义。
/// </para>
/// <para>
/// 注意：这只跟 <c>IArchiveEntry.Key</c> 有关，和图片数据本身的编码无关。
/// </para>
/// </remarks>
public static class ArchiveEncodingDetector
{
    private const int GbkCodePage = 936;

    private const int ShiftJisCodePage = 932;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private static bool _encodingProviderRegistered;

    /// <summary>
    /// 探测条目名编码。返回 <c>null</c> 表示不需要覆盖。
    /// </summary>
    /// <param name="archivePath">压缩包路径</param>
    public static Encoding? Detect(string archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            return null;

        EnsureProvider();

        var rawNames = new List<byte[]>();
        var invalidUtf8 = false;

        var options = new ReaderOptions
        {
            ArchiveEncoding = new ArchiveEncoding
            {
                // 自定义解码器只做两件事：把原始字节留下来，再用严格 UTF-8 试一次
                CustomDecoder = (bytes, index, count, _) =>
                {
                    if (count <= 0)
                        return string.Empty;

                    var raw = new byte[count];
                    Array.Copy(bytes, index, raw, 0, count);
                    rawNames.Add(raw);

                    try
                    {
                        return StrictUtf8.GetString(raw);
                    }
                    catch (DecoderFallbackException)
                    {
                        invalidUtf8 = true;
                        return string.Empty;
                    }
                },
            },
        };

        try
        {
            using var archive = ArchiveFactory.OpenArchive(archivePath, options);

            // 必须真的把 Key 取出来，自定义解码器才会被调用
            foreach (var entry in archive.Entries)
                _ = entry.Key;
        }
        catch
        {
            // 损坏、或当前版本认不出的格式：不猜，保持默认行为
            return null;
        }

        // 全部是合法 UTF-8，或名字压根没走自定义解码器（7z / RAR 的 Unicode 名字）
        if (!invalidUtf8 || rawNames.Count == 0)
            return null;

        var gbkScore = Score(rawNames, GbkCodePage);
        var shiftJisScore = Score(rawNames, ShiftJisCodePage);

        // 只有一种能严格解出来就用那种
        if (gbkScore < 0)
            return shiftJisScore >= 0 ? Use(ShiftJisCodePage) : Use(GbkCodePage);
        if (shiftJisScore < 0)
            return Use(GbkCodePage);

        // 两种都能解：含假名的更可能是日文包子，否则按 GBK（沿用老行为）
        return shiftJisScore > gbkScore ? Use(ShiftJisCodePage) : Use(GbkCodePage);
    }

    /// <summary>
    /// 用指定代码页严格解码全部名字。有任何一条解不出来返回 -1，否则返回假名字符数。
    /// </summary>
    private static int Score(List<byte[]> rawNames, int codePage)
    {
        var strict = Encoding.GetEncoding(
            codePage,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback
        );

        var kana = 0;
        foreach (var raw in rawNames)
        {
            string text;
            try
            {
                text = strict.GetString(raw);
            }
            catch (DecoderFallbackException)
            {
                return -1;
            }

            foreach (var c in text)
                if (IsKana(c))
                    kana++;
        }

        return kana;
    }

    private static bool IsKana(char c) =>
        c is >= '\u3041' and <= '\u309F' // 平假名
            or >= '\u30A1' and <= '\u30FF' // 片假名
            or '\u30FB' // ・
            or '\u30FC'; // ー

    private static Encoding Use(int codePage)
    {
        EnsureProvider();
        return Encoding.GetEncoding(codePage);
    }

    private static void EnsureProvider()
    {
        if (_encodingProviderRegistered)
            return;

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _encodingProviderRegistered = true;
    }
}
