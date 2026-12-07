using System.Text;
using System.Text.RegularExpressions;

namespace Core;

/// <summary>
/// 基于成对的括号进行解析,调用前，使用correctbracketpaircount方法确认括号是成对的。
/// 根据字符串是否包含在括号中，子字符串分为InsideContent和OutsideContent。
/// 核心：通过split本玉bracket_keepbracket来分割，再按需取字符串
///
/// </summary>
///
public static class BracketBasedStringParser
{
    internal static readonly int Length = LeftBrackets.Length;

    /// <summary>
    /// 左括号
    /// </summary>
    public const string LeftBrackets = "[【（({〈「『《〖";

    /// <summary>
    /// 右括号
    /// </summary>
    public const string RightBrackets = "]】）)}〉」』》〗";

    /// <summary>
    /// 所有括号
    /// </summary>
    public const string LeftRightBrackets = LeftBrackets + RightBrackets;

    /// <summary>
    /// 字符串中是否含有任意括号
    /// </summary>
    /// <param name="str"></param>
    /// <returns></returns>
    public static bool ContainAnyBrackets(string str)
    {
        foreach (var b in LeftRightBrackets)
            if (str.Contains(b))
                return true;
        return false;
    }

    /// <summary>
    /// 左右括号成对，入成对，则返回多少对，否则返回-1
    /// </summary>
    /// <param name="tagstring"></param>
    /// <returns></returns>
    public static int CorrectBracketPairConut(string tagstring)
    {
        int brackettype = 0;
        for (int i = 0; i < Length; i++)
        {
            int count1 = tagstring.Count(n => n == LeftBrackets[i]);
            int count2 = tagstring.Count(n => n == RightBrackets[i]);
            if (count1 != count2) return -1;
            if (count1 != 0) brackettype++;
        }

        return brackettype;
    }

    /// <summary>
    /// 获取括号内字符串，推荐此方法
    /// </summary>
    /// <param name="input"></param>
    /// <returns></returns>
    public static List<string> Get_InsideContent(string input) => Split(input).Inside;

    /// <summary>
    /// 获取括号外字符串 推荐用这个
    /// </summary>
    /// <param name="input"></param>
    /// <returns></returns>
    /// <remarks>如果这个没有括号外内容，会返回一个长度为0的list</remarks>
    public static List<string> Get_OutsideContent(string input) => Split(input).Outside;

    /// <summary>
    /// 一次扫描同时取出括号外内容和括号内内容。
    /// </summary>
    /// <param name="input">文件名（不带后缀）</param>
    /// <returns>Outside：括号外的文本片段；Inside：括号内被切分好的 tag</returns>
    /// <remarks>
    /// 单遍字符扫描，复杂度 O(n)。比分别调用 <see cref="Get_OutsideContent"/> 和
    /// <see cref="Get_InsideContent"/> 快一个数量级：那两个方法各自都要完整跑一遍
    /// <see cref="SplitByBrackets_KeepBracket"/>，而后者内部对每个片段反复做全串扫描。
    /// 需要同时要 Name 和 Tags 时请直接用这个，不要各调一次。
    /// </remarks>
    public static (List<string> Outside, List<string> Inside) Split(string input)
    {
        var outside = new List<string>();
        var inside = new List<string>();
        if (string.IsNullOrEmpty(input)) return (outside, inside);

        int len = input.Length;
        int depth = 0;
        int segmentStart = 0; // 当前片段起点
        bool inBracketGroup = false;

        for (int i = 0; i < len; i++)
        {
            char c = input[i];
            bool isLeft = LeftBrackets.Contains(c);
            bool isRight = !isLeft && RightBrackets.Contains(c);

            if (!isLeft && !isRight) continue;

            if (depth == 0)
            {
                if (!isLeft) continue; // 游离的右括号，按普通字符处理

                // 先冲刷前面的括号外文本，再从该左括号开始一段括号组
                FlushOutside(input, segmentStart, i, outside);
                depth = 1;
                segmentStart = i;
                inBracketGroup = true;
            }
            else if (isLeft)
            {
                depth++;
            }
            else if (--depth == 0)
            {
                AddTags(input, segmentStart, i + 1, inside); // 括号组整体按括号切成 tag
                segmentStart = i + 1;
                inBracketGroup = false;
            }
        }

        // 收尾：括号没闭合的剩余部分按括号外文本处理，避免丢内容
        if (inBracketGroup) AddTags(input, segmentStart, len, inside);
        else FlushOutside(input, segmentStart, len, outside);

        return (outside, inside);
    }

    private static void FlushOutside(string s, int start, int end, List<string> outside)
    {
        if (end <= start) return;

        var span = s.AsSpan(start, end - start).Trim();
        if (span.IsEmpty) return;

        // 正常情况括号外文本不含括号；含括号说明括号不成对，按老规则再切一次
        foreach (char c in span)
            if (LeftBrackets.Contains(c) || RightBrackets.Contains(c))
            {
                AddTags(s, start, end, outside);
                return;
            }

        outside.Add(span.ToString());
    }

    /// <summary>把 [start, end) 区间按任意括号切成若干 trim 过的片段</summary>
    private static void AddTags(string s, int start, int end, List<string> output)
    {
        int pieceStart = start;
        for (int i = start; i < end; i++)
        {
            char c = s[i];
            if (LeftBrackets.Contains(c) || RightBrackets.Contains(c))
            {
                if (i > pieceStart) AddPiece(s, pieceStart, i, output);
                pieceStart = i + 1;
            }
        }

        if (pieceStart < end) AddPiece(s, pieceStart, end, output);
    }

    private static void AddPiece(string s, int start, int end, List<string> output)
    {
        var span = s.AsSpan(start, end - start).Trim();
        if (!span.IsEmpty) output.Add(span.ToString());
    }

    /// <summary>
    /// 是否包含在一对括号中（不要求首尾括号是相对应的类型）
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public static bool IsIncludedInBracketPair(this string name)
    {
        if (name.Length < 2) return false;
        var start = name[0];
        var end = name[^1];
        if (LeftRightBrackets.Contains(start) && LeftRightBrackets.Contains(end)) return true;
        return false;
    }

    /// <summary>
    /// （未完成）移除其中包含的重复tag
    /// </summary>
    /// <param name="oldname">旧的名字</param>
    public static string? RemoveRepeatTag(string oldname)
    {
        // TODO 输入一个包含重复tag的名称，算出一个去掉重复tag的名称
        var pieces = SplitByBrackets_KeepBracket(oldname);
        for (var index = 0; index < pieces.Count; index++)
        {
            var piece = pieces[index];
            //var behind = pieces.GetRange(index , pieces.Count);
            if (piece.IsIncludedInBracketPair())
            {
                //var piecewithoutbracket = piece.TrimBracket();
                //foreach(var piece in _pieces.)
            }
        }

        return null;
    }

    /// <summary>
    /// 按括号进行分解，移除括号
    /// </summary>
    /// <param name="_FileDisplayName"></param>
    /// <returns></returns>
    public static List<string> SplitByBrackets(string _FileDisplayName)
    {
        var tagslist = _FileDisplayName
            .Trim()
            .Split(LeftRightBrackets.ToCharArray()) // 按括号分解为tag
            .Where(x => !string.IsNullOrWhiteSpace(x)) // 排除所有为空白的tag
            .Select(x => x.Trim()) // 所有移除首尾空白
            .ToList();
        return tagslist;
    }

    /// <summary>
    /// 按左右括号分离，保留括号
    /// </summary>
    ///
    /// <param name="_FileDisplayName"></param>
    /// <returns></returns>
    public static List<string> SplitByBrackets_KeepBracket(string _FileDisplayName)
    {
        var stringBuilder = new StringBuilder();
        var pieces = new List<string>();
        var n = new StringBuilder(_FileDisplayName);
        for (int i = n.Length - 1; i > 0; i--)
            if (LeftRightBrackets.Contains(n[i]))
            {
                n.Insert(i + 1, '/');

                n.Insert(i, '/');
            }

        // 这一步会把tag中的空格给消除，是一个小缺陷。以前使用空格有这个问题，现在换了个字符不知道有没有
        var _pieces = n.ToString().Split(['/']).Where(x => !string.IsNullOrWhiteSpace(x));

        foreach (var piece in _pieces)
        {
            stringBuilder.Append(piece);
            var result = stringBuilder.ToString();
            if (CorrectBracketPairConut(result) != -1)
            {
                pieces.Add(result);
                stringBuilder.Clear();
            }
            else
            {
                continue;
            }
        }

        return pieces;
    }

    /// <summary>
    /// 移除首位括号
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public static string TrimBracket(this string name)
    {
        if (name.IsIncludedInBracketPair())
        {
            var n = name[1..^1];
            return n.TrimBracket();
        }

        return name.Trim();
    }

    #region 缺陷，不用

    /// <summary>
    /// 获取本子名和tag，同时进行，有缺陷
    /// </summary>
    /// <param name="_FileDisplayName">传入漫画文件名（不带后缀）</param>
    /// <returns>第一个是Name，后面的是tag</returns>
    [Obsolete("有缺陷，有时候会出问题，且内部逻辑杂乱")]
    private static (string?, List<string>) Get_BothContetn(string _FileDisplayName)
    {
        bool findmanganame = false;
        string? manganame = default;
        List<string> tagslist = SplitByBrackets(_FileDisplayName);
        //var startwithleftbrackets = LeftBrackets.Contains(_FileDisplayName[0]);
        //var endwithrightbrackets = RightBrackets.Contains(_FileDisplayName[ _FileDisplayName.Length - 1]);
        foreach (var tag in tagslist) // 查找漫画名Tag，只能找出正常模式下的本子名
        {
            var tagstart = _FileDisplayName.IndexOf(tag);
            var tagend = tagstart + tag.Length - 1;

            var left1 = _FileDisplayName.LastIndexOfAny([.. RightBrackets], tagstart);
            var left2 = _FileDisplayName.LastIndexOfAny([.. LeftBrackets], tagstart);
            var right1 = _FileDisplayName.IndexOfAny([.. LeftBrackets], tagend);
            var right2 = _FileDisplayName.IndexOfAny([.. RightBrackets], tagend);
            if (
                left1 != -1 && left2 != -1 && left1 > left2
                || left1 == -1 && left2 == -1 && right1 < right2
                || right1 == -1 && right2 == -1 && right1 < right2
            )
            {
                tagslist.Remove(tag); // 如果存在，则调整位置，把Name移到tag集合头部
                manganame = tag;
                findmanganame = true;
                break;
            }
        }

        if (!findmanganame)
        {
            if (!_FileDisplayName.Any(x => LeftRightBrackets.Contains(x)))
            {
                // 无括号，则这个文件名就是本子名，且无tag
                manganame = _FileDisplayName;
                tagslist.Clear();
            }

            if (CorrectBracketPairConut(_FileDisplayName) != -1)
                //  所有tag都被括号包起来了，本子名应该未包含在括号里面，这样无法识别
                Debug.WriteLine($"无法解析出Name：\n{_FileDisplayName}");
            else
                //其他情况下的bug，应该没有了
                Debug.WriteLine($"无法解析出Name：\n{_FileDisplayName}");
        }

        return (manganame, tagslist);
    }

    /// <summary>
    /// 递归获取括号tag，未完成
    /// </summary>
    /// <param name="input"></param>
    /// <returns></returns>
    [Obsolete("功能未完成", true)]
    private static IEnumerable<string> Get_InsideContent_Recursion(string input)
    {
        // TODO 递归获取括号内内容，未完成
        return null!;
    }

    // TODO 嵌套相同括号的话无法读取
    /// <summary>
    /// 以递归的方式获取未包含在括号内的字符串
    /// </summary>
    /// <remarks>
    /// 1.嵌套相同括号则无法读取
    /// 2.只能获取第一个未包含在括号中的内容（写得时候没考虑过OutsideContent可能分成几个片段分散开来放）
    /// 基于此，使用推荐的那个
    /// </remarks>
    /// <param name="name"></param>
    /// <returns></returns>
    public static string Get_OutsideContent_Recursion(string name)
    {
        if (CorrectBracketPairConut(name) == -1) return name;
        var _name = name.Trim();

        var leftbracketindex = _name.IndexOfAny([.. LeftBrackets]);

        switch (leftbracketindex)
        {
            case 0:
                var leftbracketchar = _name[leftbracketindex];

                var index = LeftBrackets.IndexOf(leftbracketchar);

                var rightbracket = RightBrackets[index];
                var rightindex = _name.IndexOf(rightbracket);

                var subname = _name[(rightindex + 1)..];
                return Get_OutsideContent_Recursion(subname);

            case > 0:
                return _name[..leftbracketindex].Trim();
        }

        return name.Trim();
    }

    /// <summary>
    /// 使用正则表达式获取非括号内内容，有问题
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [Obsolete("功能未完成", true)]
    private static string Get_OutsideContent_Regex(string name)
    {
        var pattern = @"([\]】）\)\}]|)[^\[【（\(\{\]】）\)\}]+([\[【（\(\{]|)";
        var pattern2 = @"([\]】）\)\}]|)\S+([\[【（\(\{]|)";
        var regex = new Regex(pattern);
        var regex2 = new Regex(pattern2);
        var a = regex.Matches(name);
        List<string> strings = [];
        foreach (Match t in a)
        {
            var str = t.Value;
            strings.Add(str);
        }

        strings.Sort((x, y) => -x.Length + y.Length);
        return strings.First();
    }

    /// <summary>
    /// 通过堆栈获取括号外字符串，未完成
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [Obsolete("功能未完成", true)]
    private static string Get_OutsideContent_Stack(string name)
    {
        //Stack<char> lefts = new();
        //List<string> pieces = [];
        //StringBuilder stringBuilder = new();
        //int start;
        //for (int index = 0 ; index < name.Length ; index++)
        //{
        //    var c = name[index];
        //    if (LeftBrackets.Contains(c))
        //    {
        //        lefts.Push(c);
        //        start = index;
        //    }

        //    if (RightBrackets.Contains(c))
        //    {
        //        if (c == lefts.Peek())
        //        {
        //        }
        //    }
        //}
        return null!;
    }

    #endregion 缺陷，不用
}