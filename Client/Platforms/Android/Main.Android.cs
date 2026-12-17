using Android.Runtime;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;

//using Com.Nostra13.Universalimageloader.Core;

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
        /// 注册 Android 端图片下载器（仅 Android 需要，Desktop/Skia 不需要）。
        /// Uno 6.x 的远程图片加载是分平台实现的：
        ///  - Desktop（Skia）端用内置的 Uno.Helpers.ImageSourceHelpers.GetImageDataFromUriAsBytes 直接下载 http 图片，
        ///    不经过 IImageSourceDownloader，所以不注册也能显示；
        ///  - Android 端走 IImageSourceDownloader 接口，而 ImageSource.DefaultDownloader 默认是 null，
        ///    Image 绑定远程 http/https URL 时会抛 "No Downloader has been specified for this ImageSource..."。
        /// 因此这里必须注册，否则 Android 封面/远程图片无法显示（这就是 Android 和 Desktop 表现不一致的原因）。
        /// 必须在首个远程图片加载之前注册（封面的加载发生在导航完成、网络请求返回之后，晚于本构造函数，因此这里注册是安全的）。
        /// </summary>
        private static void ConfigureUniversalImageLoader()
        {
            ImageSource.DefaultDownloader = new AndroidImageDownloader();
        }
    }

    /// <summary>
    /// Android 端图片下载器：把远程 http/https 图片下载到本地临时文件，供 Image 控件解码显示。
    /// </summary>
    /// <remarks>
    /// <b>为什么需要它</b>
    /// Uno Platform 6.x 在 Android / iOS 等非 Windows 平台上<b>不内置</b>远程图片下载器：
    /// <see cref="ImageSource.DefaultDownloader"/> 默认是 null（Windows 原生 WinUI 自带网络下载能力，Uno 不自带）。
    /// 当 Image 的 Source 绑定到一个 http/https URL 时，Uno 内部会调用
    /// <see cref="IImageSourceDownloader.Download(CancellationToken, Uri)"/>；
    /// 若没有注册下载器，会抛 InvalidOperationException："No Downloader has been specified for this ImageSource..."。
    ///
    /// <b>接口契约</b>
    /// Download 必须把远程图片下载到<b>本地文件</b>，并返回指向该本地文件的 file:// 绝对 URI。
    /// ImageSource 拿到结果后会取 <see cref="Uri.LocalPath"/>，交给 Android 的 BitmapFactory 解码。
    ///
    /// <b>实现说明</b>
    /// 1. 只处理 http/https，其它协议（ms-appx / ms-appdata / file）原样返回，交由框架本地解析；
    /// 2. 下载到 ApplicationData.Current.TemporaryFolder，文件名用 GUID 避免冲突；
    /// 3. 复用静态 <see cref="HttpClient"/> 连接，并尊重调用方传入的 <see cref="CancellationToken"/>。
    /// </remarks>
    internal sealed class AndroidImageDownloader : IImageSourceDownloader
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
