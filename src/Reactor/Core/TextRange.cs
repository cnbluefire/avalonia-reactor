using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 半开文本区间 <c>[Start, End)</c>。对应 Compose 的 <c>TextRange</c>。
///
/// 它只是整数对，不持有字符串；<see cref="Start"/> 可以大于 <see cref="End"/>，
/// 用 <see cref="Min"/> / <see cref="Max"/> 取规范化边界。文本布局查询默认要求
/// Start &lt;= End，只有调用方主动构造反向区间时才需要自己 Normalize。
/// </summary>
public readonly record struct TextRange(int Start, int End)
{
    public static readonly TextRange Zero = new(0, 0);

    public int Length => End - Start;

    public int Min => Math.Min(Start, End);

    public int Max => Math.Max(Start, End);

    public bool Collapsed => Start == End;

    public bool Reversed => End < Start;

    public TextRange Normalized => Reversed ? new TextRange(End, Start) : this;

    /// <summary>半开区间：End 本身不算包含。</summary>
    public bool Contains(int offset) => offset >= Min && offset < Max;

    public bool Overlaps(TextRange other) => Min < other.Max && other.Min < Max;

    public TextRange Intersection(TextRange other)
    {
        var left = Math.Max(Min, other.Min);
        var right = Math.Min(Max, other.Max);
        return right <= left ? Zero : new TextRange(left, right);
    }

    public TextRange Union(TextRange other)
    {
        if (Collapsed)
            return other;

        if (other.Collapsed)
            return this;

        return new TextRange(Math.Min(Min, other.Min), Math.Max(Max, other.Max));
    }

    public TextRange Shift(int delta) => new(Start + delta, End + delta);

    public override string ToString() => $"[{Start}..{End})";
}

/// <summary>
/// <see cref="ITextLayoutRangeQuery.GetRangeForRect"/> 的最小区间单位。
/// 对应 Compose 的 <c>TextGranularity</c>：只提供字符和单词两级。
/// </summary>
public enum TextGranularity
{
    Character,
    Word,
}

/// <summary>
/// 判定“某个文本段的包围盒是否算落进目标矩形”的策略。
/// 对应 Compose 的 <c>TextInclusionStrategy</c>：把几何判断抽出来，
/// 调用方可以选择任意重叠、完全包含或中心包含。
/// </summary>
public readonly struct TextInclusionStrategy
{
    private readonly Func<Rect, Rect, bool>? _predicate;

    public TextInclusionStrategy(Func<Rect, Rect, bool> predicate)
    {
        _predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
    }

    public bool IsIncluded(Rect textBounds, Rect rect) =>
        _predicate?.Invoke(textBounds, rect) ?? false;

    /// <summary>文本段与目标矩形有任何面积重叠。</summary>
    public static TextInclusionStrategy AnyOverlap { get; } =
        new((textBounds, rect) => textBounds.Intersects(rect));

    /// <summary>文本段的包围盒完全落在目标矩形内。</summary>
    public static TextInclusionStrategy ContainsAll { get; } =
        new((textBounds, rect) =>
            rect.Width > 0 &&
            rect.Height > 0 &&
            rect.Contains(textBounds));

    /// <summary>文本段包围盒的中心落在目标矩形内。</summary>
    public static TextInclusionStrategy ContainsCenter { get; } =
        new((textBounds, rect) => rect.Contains(textBounds.Center));
}

/// <summary>
/// 与具体后端无关的范围几何算法。
///
/// 它只依赖 <see cref="ITextLayoutRangeQuery"/> 已经给出的行、单词和包围盒，
/// 不重新解释字形；因此同一套规则可以同时用于单段布局和
/// <see cref="MultiParagraphLayout"/>。
/// </summary>
public static class TextRangeGeometry
{
    /// <summary>
    /// 逐个候选段（字符或单词）取包围盒，用 <paramref name="inclusion"/>
    /// 判断是否命中 <paramref name="rect"/>，最后把命中段合并成一个范围。
    /// </summary>
    public static TextRange GetRangeForRect(
        ITextLayoutRangeQuery query,
        Rect rect,
        TextGranularity granularity,
        TextInclusionStrategy inclusion)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (rect.Width <= 0 || rect.Height <= 0 || query.LineCount <= 0)
            return TextRange.Zero;

        var firstLine = Clamp(query.GetLineForVerticalPosition(rect.Top), 0, query.LineCount - 1);
        var lastLine = Clamp(
            query.GetLineForVerticalPosition(Math.Max(rect.Top, rect.Bottom - 0.001)),
            0,
            query.LineCount - 1);

        if (lastLine < firstLine)
            return TextRange.Zero;

        var result = TextRange.Zero;

        for (var line = firstLine; line <= lastLine; line++)
        {
            var lineTop = query.GetLineTop(line);
            var lineBottom = query.GetLineBottom(line);

            // 矩形可能落在一行之间的空白里；只要纵向没有交集就跳过。
            if (lineBottom <= rect.Top || lineTop >= rect.Bottom)
                continue;

            var lineStart = Math.Max(0, query.GetLineStart(line));
            var lineEnd = Math.Max(lineStart, query.GetLineEnd(line, visibleEnd: true));

            if (granularity == TextGranularity.Character)
            {
                for (var offset = lineStart; offset < lineEnd; offset++)
                {
                    if (AnyBoxIncluded(query, new TextRange(offset, offset + 1), rect, inclusion))
                        result = result.Union(new TextRange(offset, offset + 1));
                }
            }
            else
            {
                var cursor = lineStart;

                while (cursor < lineEnd)
                {
                    var word = query.GetWordBoundary(cursor).Normalized;
                    var wordStart = Math.Max(lineStart, word.Min);
                    var wordEnd = Math.Min(lineEnd, word.Max);

                    // 后端在行尾可能返回零长度；至少前进一个字符，避免死循环。
                    if (wordEnd <= cursor)
                    {
                        cursor++;
                        continue;
                    }

                    if (AnyBoxIncluded(
                            query,
                            new TextRange(wordStart, wordEnd),
                            rect,
                            inclusion))
                    {
                        result = result.Union(new TextRange(wordStart, wordEnd));
                    }

                    cursor = wordEnd;
                }
            }
        }

        return result.Collapsed ? TextRange.Zero : result;
    }

    /// <summary>
    /// 把相邻且在同一行的包围盒合并，并按“先上后下、同一行从左到右”排序。
    /// Compose 的 <c>getBoundingBoxesForRange</c> 也做同样的规整。
    /// </summary>
    public static IReadOnlyList<Rect> MergeBoundingBoxes(IEnumerable<Rect> boxes)
    {
        ArgumentNullException.ThrowIfNull(boxes);

        var ordered = new List<Rect>();
        foreach (var box in boxes)
        {
            if (box.Width <= 0 || box.Height <= 0)
                continue;

            ordered.Add(box);
        }

        if (ordered.Count <= 1)
            return ordered;

        ordered.Sort(static (a, b) =>
        {
            var top = a.Top.CompareTo(b.Top);
            return top != 0 ? top : a.Left.CompareTo(b.Left);
        });

        var merged = new List<Rect>(ordered.Count);
        foreach (var box in ordered)
        {
            if (merged.Count == 0)
            {
                merged.Add(box);
                continue;
            }

            var last = merged[^1];
            var sameLine = Math.Abs(last.Top - box.Top) < 0.01 &&
                           Math.Abs(last.Bottom - box.Bottom) < 0.01;
            var touches = box.Left <= last.Right + 0.01;

            if (sameLine && touches)
            {
                var left = Math.Min(last.Left, box.Left);
                var right = Math.Max(last.Right, box.Right);
                merged[^1] = Rect.FromLTRB(left, last.Top, right, last.Bottom);
            }
            else
            {
                merged.Add(box);
            }
        }

        return merged;
    }

    private static bool AnyBoxIncluded(
        ITextLayoutRangeQuery query,
        TextRange range,
        Rect rect,
        TextInclusionStrategy inclusion)
    {
        if (range.Collapsed)
            return false;

        var boxes = query.FillBoundingBoxes(range, clip: false);
        foreach (var box in boxes)
        {
            if (box.Width > 0 && inclusion.IsIncluded(box, rect))
                return true;
        }

        return false;
    }

    private static int Clamp(int value, int min, int max) =>
        value < min ? min : value > max ? max : value;
}
