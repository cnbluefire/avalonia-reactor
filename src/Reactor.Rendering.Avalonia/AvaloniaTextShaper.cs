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

        return new AvaloniaTextLayout(formatted, style.Color);
    }

    public ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 没有 span 时保持和纯文本完全相同的路径。
        if (text.SpanStyles.Count == 0 && text.ParagraphStyles.Count == 0)
            return Create(text.Text, style, maxWidth);

        var paragraph = text.ParagraphStyles.Count == 1
            ? text.ParagraphStyles[0].Item
            : default;

        var alignment = paragraph.TextAlign ?? style.Alignment;
        var lineHeight = paragraph.LineHeight ?? style.LineHeight;

        var typeface = CreateTypeface(style.FontFamily, style.Weight, style.Style);
        var foreground = new ImmutableSolidColorBrush(ToAvalonia(style.Color));

        var overrides = BuildRunOverrides(text, style);

        var layout = new TextLayout(
            text.Text,
            typeface,
            style.FontSize,
            foreground,
            Map(alignment),
            Map(style.Wrapping),
            textTrimming: null,
            textDecorations: null,
            flowDirection: FlowDirection.LeftToRight,
            maxWidth: NormalizeWidth(maxWidth),
            maxHeight: double.PositiveInfinity,
            lineHeight: lineHeight > 0 ? lineHeight : double.NaN,
            letterSpacing: style.LetterSpacing,
            maxLines: 0,
            fontFeatures: null,
            textStyleOverrides: overrides);

        return new AvaloniaTextLayout(layout, style.Color, hasStyleOverrides: true);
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
/// </summary>
public sealed class AvaloniaTextLayout : ITextLayout
{
    private readonly FormattedText? _formattedText;
    private readonly TextLayout? _textLayout;
    private readonly bool _hasStyleOverrides;

    internal AvaloniaTextLayout(FormattedText formattedText, CoreColor color)
    {
        _formattedText = formattedText;
        Color = color;
    }

    internal AvaloniaTextLayout(TextLayout textLayout, CoreColor color, bool hasStyleOverrides)
    {
        _textLayout = textLayout;
        Color = color;
        _hasStyleOverrides = hasStyleOverrides;
    }

    internal FormattedText? FormattedText => _formattedText;

    internal TextLayout? TextLayout => _textLayout;

    /// <summary>整形时写进后端的默认前景色。绘制时若传入颜色不同才覆盖。</summary>
    internal CoreColor Color { get; }

    public Size Size => _formattedText is { } formatted
        ? new Size(formatted.Width, formatted.Height)
        : new Size(_textLayout!.Width, _textLayout.Height);

    public double Baseline => _formattedText?.Baseline ?? _textLayout!.Baseline;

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

        _textLayout!.Draw(context, origin);
    }
}
