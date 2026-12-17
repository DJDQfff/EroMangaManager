using System.Text;

namespace Core.Algorithm;

/// <summary>
/// 导出时的资源 key 对齐工具。
/// 将 key 中的数字按当前批次的最大位数左侧补零，使字典序与数值顺序一致；
/// 只生成用于排序的副本，不修改原始 key，也不重命名源文件。
/// </summary>
public static class ExportKeyAligner
{
    /// <summary>
    /// 对齐 key 中的数字位数，并按对齐后的 key 排序，返回对应的原始 key 列表。
    /// </summary>
    /// <param name="keys">原始资源 key，不会被修改</param>
    /// <returns>按对齐后的 key 排序的原始 key 列表</returns>
    public static List<string> AlignAndSort(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var keyList = keys.ToList();
        if (keyList.Count == 0) return keyList;

        int maxDigits = 0;
        foreach (var key in keyList)
            maxDigits = Math.Max(maxDigits, GetMaxDigitRunLength(key));

        // 没有任何数字时退回自然排序
        if (maxDigits == 0)
            return keyList.OrderBy(x => x, NaturalStringComparer.Instance).ToList();

        return keyList
            .Select(key => (Original: key, Aligned: PadNumericRuns(key, maxDigits)))
            .OrderBy(x => x.Aligned, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Original)
            .ToList();
    }

    private static int GetMaxDigitRunLength(string key)
    {
        int max = 0;
        int current = 0;
        foreach (char c in key)
        {
            if (char.IsAsciiDigit(c))
            {
                current++;
                if (current > max) max = current;
            }
            else
            {
                current = 0;
            }
        }

        return max;
    }

    private static string PadNumericRuns(string key, int maxDigits)
    {
        var builder = new StringBuilder(key.Length + 16);
        int index = 0;
        while (index < key.Length)
        {
            if (!char.IsAsciiDigit(key[index]))
            {
                builder.Append(key[index++]);
                continue;
            }

            int start = index;
            while (index < key.Length && char.IsAsciiDigit(key[index])) index++;

            int runLength = index - start;
            if (runLength < maxDigits) builder.Append('0', maxDigits - runLength);
            builder.Append(key, start, runLength);
        }

        return builder.ToString();
    }
}
