using Android.Runtime;
using Com.Nostra13.Universalimageloader.Core;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;

namespace Client.Platforms.Android
{
    [global::Android.App.Application(
        Label = "@string/ApplicationName",
        Icon = "@mipmap/icon",
        LargeHeap = true,
        HardwareAccelerated = true,
        Theme = "@style/Theme.App.Starting"
    )]
    public class Application : Microsoft.UI.Xaml.NativeApplication
    {
        static Application()
        {
            App.InitializeLogging();
        }

        public Application(IntPtr javaReference, JniHandleOwnership transfer)
            : base(() => new App(), javaReference, transfer)
        {
            ConfigureUniversalImageLoader();
        }

        /// <summary>
        /// 恢复 Uno Android 模板的 UIL 图片加载器（仅 Android 需要，Desktop/Skia 不需要）。
        /// Uno 6.x 的 Android 端不会内置远程图片加载器，需要设置 ImageSource.DefaultImageLoader；
        /// UIL 提供内存/磁盘缓存和并发请求去重，目标尺寸由 Image 传入，未传入时会按原图解码。
        /// 必须在首个远程图片加载之前初始化（封面加载晚于本构造函数，因此这里初始化是安全的）。
        /// </summary>
        private static void ConfigureUniversalImageLoader()
        {
            // 默认使用 UIL。不要改回 CustomAndroidImageDownloader：
            // 该自定义下载器实测存在全尺寸解码、列表回收后重复下载/解码、临时文件不清理堆积等问题，
            // 滚动时 janky frames 约 66%，PSS 增长约 183 MB；类定义仅保留作备用/对照。
            var config = new ImageLoaderConfiguration.Builder(Context).Build();
            ImageLoader.Instance.Init(config);
            ImageSource.DefaultImageLoader = ImageLoader.Instance.LoadImageAsync;
        }
    }

    /// <summary>
    /// 自定义 Android 图片下载器（<see cref="IImageSourceDownloader"/> 的自定义实现，不是框架默认实现）。
    /// 当前默认路径已改用 UIL（<see cref="ImageSource.DefaultImageLoader"/>），本类保留作备用/对照。
    /// </summary>
    /// <remarks>
    /// <b>背景</b>
    /// Uno Platform 6.x 在 Android 端不内置远程图片下载器，<see cref="ImageSource.DefaultDownloader"/> 默认是 null；
    /// Image 绑定 http/https URL 时会抛 InvalidOperationException："No Downloader has been specified for this ImageSource..."。
    /// 本类最初用于解决该问题。
    ///
    /// <b>接口契约</b>
    /// Download 必须把远程图片下载到本地文件，并返回指向该文件的 file:// 绝对 URI；
    /// ImageSource 拿到结果后会取 <see cref="Uri.LocalPath"/>，交给 Android 的 BitmapFactory 解码。
    ///
    /// <b>实现说明</b>
    /// 1. 只处理 http/https，其它协议（ms-appx / ms-appdata / file）原样返回，交由框架本地解析；
    /// 2. 下载到 ApplicationData.Current.TemporaryFolder，文件名用 GUID 避免冲突；
    /// 3. 复用静态 <see cref="HttpClient"/> 连接，并尊重调用方传入的 <see cref="CancellationToken"/>。
    ///
    /// <b>使用本类作为 ImageSource.DefaultDownloader 时的问题</b>
    /// 1. 全尺寸解码：本接口只能返回本地文件 URI，解码由框架完成，无法传入目标尺寸或 BitmapFactory.InSampleSize，
    ///    封面会按原图尺寸解码（实测 960x1600、1280x1780 等）。
    /// 2. 无跨实例缓存：Android 端 BitmapImage 没有进程级图片缓存，ListView 回收/重新绑定后会重复下载 + 重复解码。
    /// 3. 临时文件堆积：每次下载都写入新的 cover_{GUID} 文件且不清理，长期运行会持续占用存储。
    /// 4. 实测（Android 实机，冷启动后上下滚动 12 次）：janky frames 约 66%，滚动过程中 PSS 增长约 183 MB。
    ///
    /// 因此默认使用 UIL：<c>ImageSource.DefaultImageLoader = ImageLoader.Instance.LoadImageAsync</c>。
    /// </remarks>
    internal sealed class CustomAndroidImageDownloader : IImageSourceDownloader
    {
        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        public async Task<Uri> Download(CancellationToken ct, Uri uri)
        {
            // 只处理网络图片；其它协议（ms-appx / file / data）原样返回，交给默认逻辑
            if (uri.Scheme is not ("http" or "https"))
            {
                return uri;
            }

            using var response = await HttpClient.GetAsync(uri, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var ext = Path.GetExtension(uri.AbsolutePath);
            if (string.IsNullOrEmpty(ext))
            {
                ext = ".img";
            }

            var filePath = Path.Combine(
                ApplicationData.Current.TemporaryFolder.Path,
                $"cover_{Guid.NewGuid():N}{ext}");

            await using (var fs = File.Create(filePath))
            {
                await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
            }

            return new Uri("file://" + filePath);
        }
    }
}
