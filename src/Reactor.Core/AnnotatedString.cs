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
/// 当前只支持整段对齐和行高；逐段范围在后端还没有实现。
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
