using Core.Models;

namespace Core.DTOs;

/// <summary>
/// 一次批量随机取本子的结果：总数与本次抽中的本子一起返回，
/// 客户端切组时不用再单独请求一次 count。
/// </summary>
public class RandomMangasDTO
{
    public required string Guid { get; set; }

    /// <summary>该分组当前的本子总数</summary>
    public required int Count { get; set; }

    /// <summary>本次随机抽中的本子（不重复）</summary>
    public required List<Manga> Mangas { get; set; }
}
