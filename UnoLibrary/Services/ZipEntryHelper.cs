using Microsoft.UI.Xaml.Media.Imaging;
using SharpCompress.Archives;
using SixLabors.ImageSharp;

namespace UnoLibrary.Services;

/// <summary>
/// 压缩文件帮助类
/// </summary>
public class ZipEntryHelper
{
    /// <summary>
    /// 获取bitmapimage
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    public async Task<BitmapImage> ToBitmapImage(IArchiveEntry entry)
    {
        using var data = new MemoryStream();
        entry.WriteTo(data);
        data.Position = 0;

        if (!string.Equals(Path.GetExtension(entry.Key), ".webp", StringComparison.OrdinalIgnoreCase))
            return await CreateBitmapAsync(data);

        try
        {
            return await CreateBitmapAsync(data);
        }
        catch
        {
            data.Position = 0;
            using var image = SixLabors.ImageSharp.Image.Load(data);
            using var png = new MemoryStream();
            image.SaveAsPng(png);
            png.Position = 0;
            return await CreateBitmapAsync(png);
        }
    }

    private static async Task<BitmapImage> CreateBitmapAsync(MemoryStream data)
    {
        var bitmapImage = new BitmapImage();
        await bitmapImage.SetSourceAsync(data.AsRandomAccessStream());
        return bitmapImage; // SetSourceAsync 完成时数据已被复制到解码器，之后流可安全释放
    }
}