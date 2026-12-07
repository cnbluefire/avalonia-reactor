using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Reactor.Core;
using CoreColor = Reactor.Core.Color;
using CoreFontStyle = Reactor.Core.FontStyle;
using CoreFontWeight = Reactor.Core.FontWeight;
using CoreTextAlignment = Reactor.Core.TextAlignment;
using CoreTextDecoration = Reactor.Core.TextDecoration;
using CoreTextWrapping = Reactor.Core.TextWrapping;
using AvaloniaFontStyle = Avalonia.Media.FontStyle;
using AvaloniaFontWeight = Avalonia.Media.FontWeight;
using AvaloniaTextAlignment = Avalonia.Media.TextAlignment;
using AvaloniaTextWrapping = Avalonia.Media.TextWrapping;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// ITextShaper 的 Avalonia 实现。它负责整形和断行；
/// Core 只拿回一个 ITextLayout，不接触字形。
///
/// 纯文本走轻量的 <see cref="FormattedText"/>；带 span 的文本走
/// <see cref="TextLayout"/> + 逐段 <see cref="TextRunProperties"/>，因为
/// FormattedText 不能表达多段样式。
/// </summary>
public sealed class AvaloniaTextShaper : ITextShaper, IAnnotatedTextShaper
{
    public ITextLayout Create(string text, TextStyle style, double maxWidth)
    {
        var typeface = CreateTypeface(style.FontFamily, style.Weight, style.Style);

        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            style.FontSize,
            new SolidColorBrush(ToAvalonia(style.Color)))
        {
            TextAlignment = Map(style.Alignment),
        };

        if (!double.IsInfinity(maxWidth) && maxWidth > 0)
            formatted.MaxTextWidth = maxWidth;

        if (style.LineHeight > 0)
            formatted.LineHeight = style.LineHeight;

        // 纯文本仍用 FormattedText 绘制；查询时再按同样的断行参数惰性构建 TextLayout。
        // 这样不会为了没人调用的查询在每次测量时多整形一遍。
        return new AvaloniaTextLayout(
            formatted,
            style.Color,
            text.Length,
            () => CreatePlainQueryLayout(text, style, maxWidth));
    }

    public ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 没有 span 时保持和纯文本完全相同的路径。
        if (text.SpanStyles.Count == 0 && text.ParagraphStyles.Count == 0)
            return Create(text.Text, style, maxWidth);

        // TextMeasurer 会在调用前把 ParagraphStyle 归一化、拆成单段并合并进 TextStyle；
        // 走到这里还带范围样式，只可能是直接调用后端。此时只接受覆盖整段文本的单段样式。
        var paragraph = default(ParagraphStyle);
        if (text.ParagraphStyles.Count == 1 &&
            text.ParagraphStyles[0].Start == 0 &&
            text.ParagraphStyles[0].End == text.Length)
        {
            paragraph = text.ParagraphStyles[0].Item;
        }
        else if (text.ParagraphStyles.Count > 0)
        {
            throw new NotSupportedException(
                "AvaloniaTextShaper 只整形单段文本；多段 ParagraphStyle 请通过 TextMeasurer 拆分。");
        }

        var alignment = paragraph.TextAlign ?? style.Alignment;
        var lineHeight = paragraph.LineHeight ?? style.LineHeight;

        var overrides = BuildRunOverrides(text, style);

        var textLayout = CreateTextLayout(
            text.Text,
            style,
            maxWidth,
            Map(alignment),
            lineHeight,
            Map(style.Wrapping),
            style.LetterSpacing,
            overrides);

        return new AvaloniaTextLayout(textLayout, style.Color, text.Length, hasStyleOverrides: true);
    }

    /// <summary>
    /// 纯文本查询布局。参数必须和 <see cref="Create(string, TextStyle, double)"/> 里的
    /// <see cref="FormattedText"/> 保持一致：FormattedText 默认使用
    /// <see cref="AvaloniaTextWrapping.WrapWithOverflow"/>，且没有 letterSpacing 入口，
    /// 所以这里显式传 0，避免查询结果和实际绘制不一致。
    /// </summary>
    private static TextLayout CreatePlainQueryLayout(string text, TextStyle style, double maxWidth) =>
        CreateTextLayout(
            text,
            style,
            maxWidth,
            Map(style.Alignment),
            style.LineHeight,
            AvaloniaTextWrapping.WrapWithOverflow,
            letterSpacing: 0,
            Array.Empty<ValueSpan<TextRunProperties>>());

    private static TextLayout CreateTextLayout(
        string text,
        TextStyle style,
        double maxWidth,
        AvaloniaTextAlignment alignment,
        double lineHeight,
        AvaloniaTextWrapping wrapping,
        double letterSpacing,
        IReadOnlyList<ValueSpan<TextRunProperties>> overrides)
    {
        var typeface = CreateTypeface(style.FontFamily, style.Weight, style.Style);
        var foreground = new ImmutableSolidColorBrush(ToAvalonia(style.Color));

        return new TextLayout(
            text,
            typeface,
            style.FontSize,
            foreground,
            alignment,
            wrapping,
            textTrimming: null,
            textDecorations: null,
            flowDirection: FlowDirection.LeftToRight,
            maxWidth: NormalizeWidth(maxWidth),
            maxHeight: double.PositiveInfinity,
            lineHeight: lineHeight > 0 ? lineHeight : double.NaN,
            letterSpacing: letterSpacing,
            maxLines: 0,
            fontFeatures: null,
            textStyleOverrides: overrides);
    }

    private static IReadOnlyList<ValueSpan<TextRunProperties>> BuildRunOverrides(
        AnnotatedString text,
        TextStyle baseStyle)
    {
        if (text.Length == 0)
            return Array.Empty<ValueSpan<TextRunProperties>>();

        // 先按字符展开层叠样式，后面的 span 覆盖前面的同字段。
        var effective = new SpanStyle?[text.Length];
        foreach (var span in text.SpanStyles)
        {
            for (var i = span.Start; i < span.End; i++)
            {
                effective[i] = effective[i] is { } existing
                    ? existing.Merge(span.Item)
                    : span.Item;
            }
        }

        var overrides = new List<ValueSpan<TextRunProperties>>();
        var start = 0;

        while (start < text.Length)
        {
            var spanStyle = effective[start];
            var end = start + 1;

            while (end < text.Length && Nullable.Equals(effective[end], spanStyle))
                end++;

            if (spanStyle is { } value)
            {
                overrides.Add(new ValueSpan<TextRunProperties>(
                    start,
                    end - start,
                    CreateRunProperties(value, baseStyle)));
            }

            start = end;
        }

        return overrides;
    }

    private static TextRunProperties CreateRunProperties(SpanStyle span, TextStyle baseStyle)
    {
        var typeface = CreateTypeface(
            span.FontFamily ?? baseStyle.FontFamily,
            span.Weight ?? baseStyle.Weight,
            span.Style ?? baseStyle.Style);

        var foreground = new ImmutableSolidColorBrush(ToAvalonia(span.Color ?? baseStyle.Color));
        var background = span.Background is { } backgroundValue
            ? new ImmutableSolidColorBrush(ToAvalonia(backgroundValue))
            : null;

        var decorations = span.Decoration switch
        {
            CoreTextDecoration.Underline => TextDecorations.Underline,
            CoreTextDecoration.LineThrough => TextDecorations.Strikethrough,
            _ => null,
        };

        return new GenericTextRunProperties(
            typeface,
            span.FontSize ?? baseStyle.FontSize,
            decorations,
            foreground,
            background);
    }

    private static Typeface CreateTypeface(string family, CoreFontWeight weight, CoreFontStyle style) =>
        new(
            new FontFamily(family),
            Map(style),
            (AvaloniaFontWeight)(int)weight);

    private static double NormalizeWidth(double maxWidth) =>
        !double.IsInfinity(maxWidth) && maxWidth > 0 ? maxWidth : double.PositiveInfinity;

    private static AvaloniaFontStyle Map(CoreFontStyle style) => style switch
    {
        CoreFontStyle.Italic => AvaloniaFontStyle.Italic,
        CoreFontStyle.Oblique => AvaloniaFontStyle.Oblique,
        _ => AvaloniaFontStyle.Normal,
    };

    private static AvaloniaTextAlignment Map(CoreTextAlignment alignment) => alignment switch
    {
        CoreTextAlignment.Center => AvaloniaTextAlignment.Center,
        CoreTextAlignment.Right => AvaloniaTextAlignment.Right,
        CoreTextAlignment.Justify => AvaloniaTextAlignment.Justify,
        _ => AvaloniaTextAlignment.Left,
    };

    private static AvaloniaTextWrapping Map(CoreTextWrapping wrapping) => wrapping switch
    {
        CoreTextWrapping.Wrap => AvaloniaTextWrapping.Wrap,
        CoreTextWrapping.WrapWithOverflow => AvaloniaTextWrapping.WrapWithOverflow,
        _ => AvaloniaTextWrapping.NoWrap,
    };

    internal static global::Avalonia.Media.Color ToAvalonia(CoreColor color) =>
        new(color.A, color.R, color.G, color.B);
}

/// <summary>
/// 已经整形好的文本。后端绘制时才把它变成 <see cref="FormattedText.Draw"/> 或
/// <see cref="TextLayout.Draw"/>。
///
/// 两种模式共存：纯文本用 FormattedText，带 span 的文本用 TextLayout。
/// 带 span 时颜色在整形阶段已经烘进每个 run；绘制阶段再传不同颜色无法无重建地覆盖，
/// 所以这里会显式报错，而不是画出错误颜色。
///
/// 查询能力由 <see cref="ITextLayoutQuery"/> 提供。带 span 的文本直接使用整形时的
/// <see cref="TextLayout"/>；纯文本在第一次查询时才按相同的断行参数构建查询用
/// <see cref="TextLayout"/>，避免没人查询时多整形一遍。
/// </summary>
public sealed class AvaloniaTextLayout : ITextLayout, ITextLayoutQuery
{
    private readonly FormattedText? _formattedText;
    private readonly Func<TextLayout>? _queryLayoutFactory;
    private readonly int _textLength;
    private readonly bool _hasStyleOverrides;
    private TextLayout? _textLayout;

    internal AvaloniaTextLayout(
        FormattedText formattedText,
        CoreColor color,
        int textLength,
        Func<TextLayout> queryLayoutFactory)
    {
        _formattedText = formattedText;
        Color = color;
        _textLength = textLength;
        _queryLayoutFactory = queryLayoutFactory;
    }

    internal AvaloniaTextLayout(TextLayout textLayout, CoreColor color, int textLength, bool hasStyleOverrides)
    {
        _textLayout = textLayout;
        Color = color;
        _textLength = textLength;
        _hasStyleOverrides = hasStyleOverrides;
    }

    internal FormattedText? FormattedText => _formattedText;

    internal TextLayout? TextLayout => _textLayout;

    /// <summary>整形时写进后端的默认前景色。绘制时若传入颜色不同才覆盖。</summary>
    internal CoreColor Color { get; }

    public Size Size => _formattedText is { } formatted
        ? new Size(formatted.Width, formatted.Height)
        : new Size(QueryLayout.Width, QueryLayout.Height);

    public double Baseline => _formattedText?.Baseline ?? QueryLayout.Baseline;

    public void Draw(ITextDrawingContext context, Point origin, CoreColor color) =>
        context.DrawTextLayout(this, origin, color);

    internal void DrawTo(DrawingContext context, global::Avalonia.Point origin, CoreColor color)
    {
        if (_formattedText is { } formatted)
        {
            if (!Color.Equals(color))
                formatted.SetForegroundBrush(new ImmutableSolidColorBrush(AvaloniaTextShaper.ToAvalonia(color)));

            context.DrawText(formatted, origin);
            return;
        }

        if (_hasStyleOverrides && !Color.Equals(color))
        {
            throw new NotSupportedException(
                "带 span 样式的 AnnotatedString 不支持在绘制阶段覆盖颜色；" +
                "请在 SpanStyle / TextStyle 里设置颜色。");
        }

        QueryLayout.Draw(context, origin);
    }

    // ---- ITextLayoutQuery -------------------------------------------------

    public int LineCount => Math.Max(1, QueryLayout.TextLines.Count);

    public int GetLineStart(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line?.FirstTextSourceIndex ?? 0;
    }

    public int GetLineEnd(int lineIndex, bool visibleEnd = false)
    {
        var line = LineOrNull(lineIndex);
        if (line is null)
            return 0;

        var end = line.FirstTextSourceIndex + line.Length;
        if (!visibleEnd)
            return end;

        // 去掉行尾换行和尾随空白；和 Compose 的 getLineEnd(visibleEnd = true) 对齐。
        var visible = end - line.NewLineLength - line.TrailingWhitespaceLength;
        return Math.Clamp(visible, line.FirstTextSourceIndex, end);
    }

    public double GetLineTop(int lineIndex)
    {
        ValidateLine(lineIndex);

        var lines = QueryLayout.TextLines;
        var top = 0.0;
        for (var i = 0; i < lineIndex; i++)
            top += lines[i].Height;

        return top;
    }

    public double GetLineBottom(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : GetLineTop(lineIndex) + line.Height;
    }

    public double GetLineBaseline(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : GetLineTop(lineIndex) + line.Baseline;
    }

    public double GetLineLeft(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line?.Start ?? 0;
    }

    public double GetLineRight(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : line.Start + line.WidthIncludingTrailingWhitespace;
    }

    public int GetLineForOffset(int offset)
    {
        if (offset <= 0 || _textLength == 0)
            return 0;

        if (offset >= _textLength)
            return LineCount - 1;

        if (QueryLayout.TextLines.Count == 0)
            return 0;

        // trailingEdge = false：offset 正好落在下一行行首时归下一行；
        // 落在换行符上时归当前行，和 Compose 的 getLineForOffset 一致。
        var line = QueryLayout.GetLineIndexFromCharacterIndex(offset, trailingEdge: false);
        return Math.Clamp(line, 0, LineCount - 1);
    }

    public int GetLineForVerticalPosition(double vertical)
    {
        if (vertical <= 0 || QueryLayout.TextLines.Count == 0)
            return 0;

        var lines = QueryLayout.TextLines;
        var y = 0.0;
        for (var i = 0; i < lines.Count; i++)
        {
            y += lines[i].Height;
            if (vertical < y)
                return i;
        }

        return LineCount - 1;
    }

    public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
    {
        ValidateOffset(offset);

        // 当前后端只整形 LTR；usePrimaryDirection 只在 BiDi 方向切换点才有区别。
        return QueryLayout.HitTestTextPosition(offset).X;
    }

    public int GetOffsetForPosition(Point position)
    {
        if (_textLength == 0 || QueryLayout.TextLines.Count == 0)
            return 0;

        var height = 0.0;
        foreach (var line in QueryLayout.TextLines)
            height += line.Height;

        // Compose 的 Android 实现：纵向超过最后一行时返回文本长度。
        if (position.Y >= height)
            return _textLength;

        var hit = QueryLayout.HitTestPoint(
            new global::Avalonia.Point(position.X, Math.Max(0, position.Y)));

        return Math.Clamp(hit.TextPosition, 0, _textLength);
    }

    public Rect GetBoundingBox(int offset)
    {
        ValidateOffset(offset);

        if (offset >= _textLength)
            return GetCursorRect(offset);

        var line = GetLineForOffset(offset);
        var left = GetHorizontalPosition(offset, usePrimaryDirection: true);
        var lineEnd = GetLineEnd(line);

        // offset 位于行尾（换行符或软换行的最后一个字符）时，右边取行右边界；
        // 否则取下一个字符的插入点。对应 Compose getBoundingBox 的 upstream 处理。
        var right = offset >= lineEnd - 1
            ? GetLineRight(line)
            : GetHorizontalPosition(offset + 1, usePrimaryDirection: true);

        var top = GetLineTop(line);
        var bottom = GetLineBottom(line);

        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public Rect GetCursorRect(int offset)
    {
        ValidateOffset(offset);

        var line = GetLineForOffset(offset);
        var x = GetHorizontalPosition(offset, usePrimaryDirection: true);
        var top = GetLineTop(line);
        var bottom = GetLineBottom(line);

        // 光标宽度不在这里计算：左右边界都等于插入点 x，调用方按需加宽。
        return new Rect(x, top, 0, Math.Max(0, bottom - top));
    }

    private TextLayout QueryLayout => _textLayout ??= _queryLayoutFactory!();

    private TextLine? LineOrNull(int lineIndex)
    {
        ValidateLine(lineIndex);

        var lines = QueryLayout.TextLines;
        return lines.Count == 0 ? null : lines[lineIndex];
    }

    private void ValidateLine(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= LineCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lineIndex),
                lineIndex,
                $"行索引必须在 [0, {LineCount}) 内。");
        }
    }

    private void ValidateOffset(int offset)
    {
        if (offset < 0 || offset > _textLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offset),
                offset,
                $"offset 必须在 [0, {_textLength}] 内。");
        }
    }
}
