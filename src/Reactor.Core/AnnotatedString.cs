using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Reactor.Core;

/// <summary>文本装饰。对应 Compose 的 <c>TextDecoration</c> 子集。</summary>
public enum TextDecoration
{
    None,
    Underline,
    LineThrough,
}

/// <summary>
/// 一段字符范围上的样式覆盖。对应 Compose 的 <c>Range&lt;SpanStyle&gt;</c>。
///
/// 名字加了 <c>Annotated</c> 前缀，避免和 <see cref="System.Range"/> 冲突；
/// <see cref="Start"/> 包含、<see cref="End"/> 不包含，和 C# 字符串切片一致。
/// </summary>
public readonly record struct AnnotatedRange<T>(T Item, int Start, int End)
{
    public int Length => End - Start;

    public override string ToString() => $"[{Start}..{End}) {Item}";
}

/// <summary>
/// 字符级样式覆盖。对应 Compose 的 <c>SpanStyle</c> 子集。
///
/// 字段是“可选覆盖”：null 表示继承基础 <see cref="TextStyle"/>。
/// 当前子集只包含 Avalonia 能按 run 生效的部分：颜色、字体、字号、字重、字形、
/// 背景色和装饰。Compose 的 <c>letterSpacing</c> / <c>baselineShift</c> /
/// <c>shadow</c> 等没有逐 run 后端支持，暂不放进这个类型，避免“设了但没效果”。
/// </summary>
public readonly record struct SpanStyle(
    Color? Color = null,
    string? FontFamily = null,
    double? FontSize = null,
    FontWeight? Weight = null,
    FontStyle? Style = null,
    Color? Background = null,
    TextDecoration? Decoration = null)
{
    /// <summary>
    /// 把 <paramref name="other"/> 合并进来；<paramref name="other"/> 里非 null 的字段优先。
    /// 对应 Compose 的 <c>SpanStyle.merge</c>。
    /// </summary>
    public SpanStyle Merge(SpanStyle other) => new(
        other.Color ?? Color,
        other.FontFamily ?? FontFamily,
        other.FontSize ?? FontSize,
        other.Weight ?? Weight,
        other.Style ?? Style,
        other.Background ?? Background,
        other.Decoration ?? Decoration);
}

/// <summary>
/// 段落级样式覆盖。对应 Compose 的 <c>ParagraphStyle</c> 子集。
///
/// 当前只支持对齐和行高；但范围语义和 Compose 一致：一个范围就是一段，
/// 段与段可以相邻、嵌套或完全重合，不能部分重叠。缺口由默认段落样式补齐。
/// </summary>
public readonly record struct ParagraphStyle(
    TextAlignment? TextAlign = null,
    double? LineHeight = null)
{
    public ParagraphStyle Merge(ParagraphStyle other) => new(
        other.TextAlign ?? TextAlign,
        other.LineHeight ?? LineHeight);
}

/// <summary>
/// 带 span 样式的文本。对应 Compose 的 <c>AnnotatedString</c>。
///
/// 它是不可变值对象：<see cref="WithStyle"/> / <see cref="SubSequence"/> 返回新实例。
/// <see cref="SpanStyles"/> 的顺序就是层叠顺序，后面的 span 覆盖前面的同字段。
/// </summary>
public sealed class AnnotatedString : IEquatable<AnnotatedString>
{
    private static readonly IReadOnlyList<AnnotatedRange<SpanStyle>> NoSpans =
        Array.Empty<AnnotatedRange<SpanStyle>>();

    private static readonly IReadOnlyList<AnnotatedRange<ParagraphStyle>> NoParagraphs =
        Array.Empty<AnnotatedRange<ParagraphStyle>>();

    public static readonly AnnotatedString Empty = new(string.Empty);

    public AnnotatedString(string text)
        : this(text, NoSpans, NoParagraphs)
    {
    }

    private AnnotatedString(
        string text,
        IReadOnlyList<AnnotatedRange<SpanStyle>> spanStyles,
        IReadOnlyList<AnnotatedRange<ParagraphStyle>> paragraphStyles)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        SpanStyles = spanStyles;
        ParagraphStyles = paragraphStyles;
        ValidateParagraphStyles(paragraphStyles);
    }

    public string Text { get; }

    public int Length => Text.Length;

    public IReadOnlyList<AnnotatedRange<SpanStyle>> SpanStyles { get; }

    public IReadOnlyList<AnnotatedRange<ParagraphStyle>> ParagraphStyles { get; }

    /// <summary>截取子串，并把与新区间相交的 span 平移、裁剪到新坐标。</summary>
    public AnnotatedString SubSequence(int start, int end)
    {
        ValidateRange(start, end, Length);

        var spans = new List<AnnotatedRange<SpanStyle>>();
        foreach (var span in SpanStyles)
        {
            var from = Math.Max(span.Start, start);
            var to = Math.Min(span.End, end);
            if (to > from)
                spans.Add(new AnnotatedRange<SpanStyle>(span.Item, from - start, to - start));
        }

        var paragraphs = new List<AnnotatedRange<ParagraphStyle>>();
        foreach (var paragraph in ParagraphStyles)
        {
            var from = Math.Max(paragraph.Start, start);
            var to = Math.Min(paragraph.End, end);
            if (to > from)
                paragraphs.Add(new AnnotatedRange<ParagraphStyle>(paragraph.Item, from - start, to - start));
        }

        return new AnnotatedString(
            Text.Substring(start, end - start),
            spans,
            paragraphs);
    }

    /// <summary>
    /// 截取子串，但丢掉所有 <see cref="ParagraphStyle"/>。
    /// 对应 Compose 的 <c>substringWithoutParagraphStyles</c>：拆分段落时，
    /// 段落样式已经合并进该段的 <see cref="TextStyle"/>，不应该再被后端当成范围样式。
    /// </summary>
    internal AnnotatedString SubSequenceWithoutParagraphStyles(int start, int end)
    {
        ValidateRange(start, end, Length);

        var spans = new List<AnnotatedRange<SpanStyle>>();
        foreach (var span in SpanStyles)
        {
            var from = Math.Max(span.Start, start);
            var to = Math.Min(span.End, end);
            if (to > from)
                spans.Add(new AnnotatedRange<SpanStyle>(span.Item, from - start, to - start));
        }

        return new AnnotatedString(
            Text.Substring(start, end - start),
            spans,
            NoParagraphs);
    }

    /// <summary>
    /// 把可嵌套的段落样式范围压成一组首尾相接、覆盖整段文本的段落范围。
    /// 对应 Compose 的 <c>normalizedParagraphStyles</c>：
    /// 缺口填默认样式，嵌套范围与外层逐字段合并，同级完全重合的范围也合并。
    ///
    /// 结果满足：<c>result[0].Start == 0</c>、每段 <c>Start == 上一段 End</c>、
    /// 最后一段 <c>End == Length</c>；空文本返回一个 <c>[0, 0)</c> 的默认段。
    /// </summary>
    internal IReadOnlyList<AnnotatedRange<ParagraphStyle>> NormalizedParagraphStyles(
        ParagraphStyle defaultStyle)
    {
        var sorted = ParagraphStyles.OrderBy(range => range.Start).ToList();
        var result = new List<AnnotatedRange<ParagraphStyle>>();

        // lastAdded：已经写进 result 的右边界。
        // stack：尚未结束的外层段落，越靠栈顶越内层，每一项都已经和父级合并过。
        var lastAdded = 0;
        var stack = new List<AnnotatedRange<ParagraphStyle>>();

        foreach (var range in sorted)
        {
            var current = new AnnotatedRange<ParagraphStyle>(
                defaultStyle.Merge(range.Item),
                range.Start,
                range.End);

            // 先把外层段落中位于当前段起点之前的部分切出来。
            while (lastAdded < current.Start && stack.Count > 0)
            {
                var enclosing = stack[^1];

                if (current.Start < enclosing.End)
                {
                    result.Add(new AnnotatedRange<ParagraphStyle>(
                        enclosing.Item,
                        lastAdded,
                        current.Start));
                    lastAdded = current.Start;
                }
                else
                {
                    result.Add(new AnnotatedRange<ParagraphStyle>(
                        enclosing.Item,
                        lastAdded,
                        enclosing.End));
                    lastAdded = enclosing.End;

                    while (stack.Count > 0 && lastAdded == stack[^1].End)
                        stack.RemoveAt(stack.Count - 1);
                }
            }

            // 栈已空但还没走到当前段起点，说明中间是默认段落。
            if (lastAdded < current.Start)
            {
                result.Add(new AnnotatedRange<ParagraphStyle>(
                    defaultStyle,
                    lastAdded,
                    current.Start));
                lastAdded = current.Start;
            }

            // 把当前段压栈，并与栈顶的外层段落合并。
            if (stack.Count > 0)
            {
                var enclosing = stack[^1];

                if (enclosing.Start == current.Start && enclosing.End == current.End)
                {
                    // 完全重合：合并成一个段，不产生嵌套。
                    stack.RemoveAt(stack.Count - 1);
                    stack.Add(new AnnotatedRange<ParagraphStyle>(
                        enclosing.Item.Merge(current.Item),
                        current.Start,
                        current.End));
                }
                else if (enclosing.Start == enclosing.End)
                {
                    // 零长度段：先把它单独写出去，再用当前段替换。
                    result.Add(enclosing);
                    stack.RemoveAt(stack.Count - 1);
                    stack.Add(current);
                }
                else if (enclosing.End < current.End)
                {
                    // 构造时已经拒绝部分重叠，这里只做防御。
                    throw new ArgumentException(
                        "ParagraphStyle 范围不允许部分重叠。",
                        nameof(ParagraphStyles));
                }
                else
                {
                    stack.Add(new AnnotatedRange<ParagraphStyle>(
                        enclosing.Item.Merge(current.Item),
                        current.Start,
                        current.End));
                }
            }
            else
            {
                stack.Add(current);
            }
        }

        // 清空栈：每个外层段落一直延伸到它的右边界。
        while (lastAdded <= Length && stack.Count > 0)
        {
            var enclosing = stack[^1];
            result.Add(new AnnotatedRange<ParagraphStyle>(
                enclosing.Item,
                lastAdded,
                enclosing.End));
            lastAdded = enclosing.End;

            while (stack.Count > 0 && lastAdded == stack[^1].End)
                stack.RemoveAt(stack.Count - 1);
        }

        // 最后一个段落样式之后可能还有默认文本。
        if (lastAdded < Length)
        {
            result.Add(new AnnotatedRange<ParagraphStyle>(
                defaultStyle,
                lastAdded,
                Length));
        }

        // 空文本没有任何段落样式时，Compose 也会造一个长度为 0 的默认段。
        if (result.Count == 0)
            result.Add(new AnnotatedRange<ParagraphStyle>(defaultStyle, 0, 0));

        return result;
    }

    /// <summary>在 [start, end) 上追加一层样式；返回新实例。</summary>
    public AnnotatedString WithStyle(SpanStyle style, int start = 0, int end = -1)
    {
        if (end < 0)
            end = Length;

        ValidateRange(start, end, Length);

        if (end == start)
            return this;

        var spans = new List<AnnotatedRange<SpanStyle>>(SpanStyles)
        {
            new(style, start, end),
        };

        return new AnnotatedString(Text, spans, ParagraphStyles);
    }

    /// <summary>在 [start, end) 上追加一段段落样式；返回新实例。</summary>
    public AnnotatedString WithParagraphStyle(ParagraphStyle style, int start = 0, int end = -1)
    {
        if (end < 0)
            end = Length;

        ValidateRange(start, end, Length);

        if (end == start)
            return this;

        var paragraphs = new List<AnnotatedRange<ParagraphStyle>>(ParagraphStyles)
        {
            new(style, start, end),
        };

        return new AnnotatedString(Text, SpanStyles, paragraphs);
    }

    public static AnnotatedString operator +(AnnotatedString left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        return new Builder().Append(left).Append(right).ToAnnotatedString();
    }

    public static AnnotatedString operator +(string left, AnnotatedString right)
    {
        ArgumentNullException.ThrowIfNull(right);
        return new Builder().Append(left).Append(right).ToAnnotatedString();
    }

    public bool Equals(AnnotatedString? other) =>
        other is not null &&
        Text == other.Text &&
        SpanStyles.SequenceEqual(other.SpanStyles) &&
        ParagraphStyles.SequenceEqual(other.ParagraphStyles);

    public override bool Equals(object? obj) => obj is AnnotatedString other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(Text, SpanStyles.Count, ParagraphStyles.Count);

    public override string ToString() => $"AnnotatedString(\"{Text}\", spans={SpanStyles.Count})";

    internal static void ValidateRange(int start, int end, int length)
    {
        if (start < 0 || start > length)
            throw new ArgumentOutOfRangeException(nameof(start));

        if (end < start || end > length)
            throw new ArgumentOutOfRangeException(nameof(end));
    }

    /// <summary>
    /// 段落范围只能相邻、嵌套或完全重合，不能部分重叠。
    /// 对应 Compose <c>AnnotatedString</c> 构造时的校验：按起点排序后，
    /// 用一个“尚未结束的外层右边界”栈判断当前段是否越过任何外层。
    /// </summary>
    private static void ValidateParagraphStyles(
        IReadOnlyList<AnnotatedRange<ParagraphStyle>> paragraphStyles)
    {
        if (paragraphStyles.Count < 2)
            return;

        var sorted = paragraphStyles.OrderBy(range => range.Start).ToList();
        var previousEnds = new List<int> { sorted[0].End };

        for (var i = 1; i < sorted.Count; i++)
        {
            var current = sorted[i];

            while (previousEnds.Count > 0)
            {
                var previousEnd = previousEnds[^1];

                if (current.Start >= previousEnd)
                {
                    previousEnds.RemoveAt(previousEnds.Count - 1);
                    continue;
                }

                if (current.End > previousEnd)
                {
                    throw new ArgumentException(
                        $"ParagraphStyle 范围不允许部分重叠：[{current.Start}, {current.End}) " +
                        $"越过了外层右边界 {previousEnd}。",
                        nameof(paragraphStyles));
                }

                break;
            }

            previousEnds.Add(current.End);
        }
    }

    /// <summary>
    /// 逐段构建 <see cref="AnnotatedString"/>。对应 Compose 的 <c>AnnotatedString.Builder</c>。
    /// 用 <see cref="WithStyle"/> 包住一段 append，等价于 Compose 的 <c>withStyle { }</c>。
    /// </summary>
    public sealed class Builder
    {
        private readonly StringBuilder _text = new();
        private readonly List<AnnotatedRange<SpanStyle>> _spanStyles = new();
        private readonly List<AnnotatedRange<ParagraphStyle>> _paragraphStyles = new();
        private readonly Stack<(int Start, SpanStyle Style)> _spanStack = new();

        public int Length => _text.Length;

        public Builder Append(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            _text.Append(text);
            return this;
        }

        public Builder Append(char value)
        {
            _text.Append(value);
            return this;
        }

        public Builder Append(AnnotatedString text)
        {
            ArgumentNullException.ThrowIfNull(text);

            var offset = _text.Length;
            _text.Append(text.Text);

            foreach (var span in text.SpanStyles)
                _spanStyles.Add(new AnnotatedRange<SpanStyle>(span.Item, span.Start + offset, span.End + offset));

            foreach (var paragraph in text.ParagraphStyles)
            {
                _paragraphStyles.Add(new AnnotatedRange<ParagraphStyle>(
                    paragraph.Item,
                    paragraph.Start + offset,
                    paragraph.End + offset));
            }

            return this;
        }

        public void PushStyle(SpanStyle style) => _spanStack.Push((_text.Length, style));

        public void Pop()
        {
            if (_spanStack.Count == 0)
                throw new InvalidOperationException("没有可弹出的 span 样式。");

            var (start, style) = _spanStack.Pop();
            if (_text.Length > start)
                _spanStyles.Add(new AnnotatedRange<SpanStyle>(style, start, _text.Length));
        }

        /// <summary>包住一段构建过程：进入时压栈，退出时出栈，异常也会出栈。</summary>
        public void WithStyle(SpanStyle style, Action<Builder> block)
        {
            ArgumentNullException.ThrowIfNull(block);

            PushStyle(style);
            try
            {
                block(this);
            }
            finally
            {
                Pop();
            }
        }

        public void AddStyle(SpanStyle style, int start, int end) =>
            _spanStyles.Add(new AnnotatedRange<SpanStyle>(
                style,
                Validate(start, end),
                end));

        public void AddParagraphStyle(ParagraphStyle style, int start, int end) =>
            _paragraphStyles.Add(new AnnotatedRange<ParagraphStyle>(
                style,
                Validate(start, end),
                end));

        public AnnotatedString ToAnnotatedString()
        {
            if (_spanStack.Count > 0)
                throw new InvalidOperationException("还有未弹出的 span 样式；请成对调用 PushStyle / Pop。");

            return new AnnotatedString(_text.ToString(), _spanStyles, _paragraphStyles);
        }

        private int Validate(int start, int end)
        {
            ValidateRange(start, end, _text.Length);
            return start;
        }
    }
}
