namespace Core.Services;

/// <summary>
/// 目标路径已被同名的文件或文件夹占用，重命名/移动被拒绝。
/// </summary>
/// <remarks>
/// 继承 <see cref="IOException"/> 是刻意的：现存调用点大多是 <c>catch (IOException)</c> 兜底，
/// 这样既能保持老的兜底分支继续生效，又能让需要区分「重名」和「磁盘故障」的调用点单独捕获本类型。
/// </remarks>
public sealed class MangaNameConflictException(string targetPath)
    : IOException($"目标已存在同名文件或文件夹：{targetPath}")
{
    /// <summary>引起冲突的目标路径</summary>
    public string TargetPath { get; } = targetPath;
}
