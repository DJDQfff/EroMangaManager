using System.IO;
using System.Runtime.InteropServices;

namespace UnoLibrary.Services;

/// <summary>
/// Linux 桌面实现：删除时通过 libgio 移入 FreeDesktop 回收站。
/// </summary>
public class MangaIO_Linux(CoverHelper coverHelper) : MangaIO
{
    private const string GioLibrary = "libgio-2.0.so.0";

    public override bool SupportsTrash => IsGioAvailable();

    public override string? TrashMissingLibrary => IsGioAvailable() ? null : GioLibrary;

    private static bool IsGioAvailable()
    {
        try
        {
            if (!NativeLibrary.TryLoad(GioLibrary, out var handle))
                return false;
            NativeLibrary.Free(handle);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public override async Task<string> GetCoverFile(Manga manga)
    {
        try
        {
            var coverpath = manga switch
            {
                FolderManga folder => await Task.Run(() =>
                    LoadCoverFromInternalFolder(folder.FilePath)
                ),
                ArchiveManga archive => await coverHelper.TryCreatCoverFileAsync(archive, null),
            };

            return coverpath ?? coverHelper.DefaultCoverUri;
        }
        catch (Exception exception)
        {
            Debug.WriteLine(exception.Message);
            return coverHelper.ErrorCoverUri;
        }
    }

    public override Task Delete(Manga manga) =>
        manga switch
        {
            FolderManga folder => TrashAsync(folder.FilePath),
            ArchiveManga archive => TrashAsync(archive.FilePath),
            _ => base.Delete(manga),
        };

    private static Task TrashAsync(string path) => Task.Run(() => MoveToTrash(path));

    private static void MoveToTrash(string path)
    {
        var file = IntPtr.Zero;
        var error = IntPtr.Zero;

        try
        {
            file = g_file_new_for_path(Path.GetFullPath(path));
            if (file == IntPtr.Zero)
                throw new IOException($"无法移动到回收站：{path}");

            if (g_file_trash(file, IntPtr.Zero, out error) == 0)
            {
                var message = GetErrorMessage(error) ?? "未知错误";
                throw new IOException($"无法移动到回收站：{message}");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new IOException("无法移动到回收站：缺少 libgio-2.0 库（请安装 glib2）。", ex);
        }
        finally
        {
            if (error != IntPtr.Zero)
                g_error_free(error);
            if (file != IntPtr.Zero)
                g_object_unref(file);
        }
    }

    private static string? GetErrorMessage(IntPtr error)
    {
        if (error == IntPtr.Zero)
            return null;

        var gerror = Marshal.PtrToStructure<GError>(error);
        return Marshal.PtrToStringUTF8(gerror.Message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GError
    {
        public uint Domain;
        public int Code;
        public IntPtr Message;
    }

    [DllImport(GioLibrary, EntryPoint = "g_file_new_for_path")]
    private static extern IntPtr g_file_new_for_path(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path
    );

    [DllImport(GioLibrary, EntryPoint = "g_file_trash")]
    private static extern int g_file_trash(IntPtr file, IntPtr cancellable, out IntPtr error);

    [DllImport(GioLibrary, EntryPoint = "g_object_unref")]
    private static extern void g_object_unref(IntPtr obj);

    [DllImport(GioLibrary, EntryPoint = "g_error_free")]
    private static extern void g_error_free(IntPtr error);
}
