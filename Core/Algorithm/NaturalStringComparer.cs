namespace Core.Algorithm;

/// <summary>
/// 自然排序比较器：把字符串里的连续数字按数值大小比较，而不是逐字符比较。
/// 例如 <c>1.jpg</c> &lt; <c>2.jpg</c> &lt; <c>9.jpg</c> &lt; <c>10.jpg</c> &lt; <c>11.jpg</c>。
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    /// <summary>共享实例</summary>
    public static NaturalStringComparer Instance { get; } = new();

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int ix = 0;
        int iy = 0;

        while (ix < x.Length && iy < y.Length)
        {
            if (char.IsAsciiDigit(x[ix]) && char.IsAsciiDigit(y[iy]))
            {
                // 跳过前导零后，先比较有效数字位数，再逐位比较，避免大数溢出
                while (ix < x.Length && x[ix] == '0') ix++;
                while (iy < y.Length && y[iy] == '0') iy++;

                int startX = ix;
                int startY = iy;
                while (ix < x.Length && char.IsAsciiDigit(x[ix])) ix++;
                while (iy < y.Length && char.IsAsciiDigit(y[iy])) iy++;

                int lengthX = ix - startX;
                int lengthY = iy - startY;
                if (lengthX != lengthY) return lengthX.CompareTo(lengthY);

                int digitCmp = string.CompareOrdinal(x, startX, y, startY, lengthX);
                if (digitCmp != 0) return digitCmp;
                continue;
            }

            int charCmp = char
                .ToUpperInvariant(x[ix])
                .CompareTo(char.ToUpperInvariant(y[iy]));
            if (charCmp != 0) return charCmp;

            ix++;
            iy++;
        }

        return (x.Length - ix).CompareTo(y.Length - iy);
    }
}
