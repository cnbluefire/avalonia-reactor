using System;
using System.Globalization;
using Avalonia.Media;
using Reactor.Core;
using CoreColor = Reactor.Core.Color;
using CoreFontStyle = Reactor.Core.FontStyle;
using CoreTextAlignment = Reactor.Core.TextAlignment;
using AvaloniaFontStyle = Avalonia.Media.FontStyle;
using AvaloniaFontWeight = Avalonia.Media.FontWeight;
using AvaloniaTextAlignment = Avalonia.Media.TextAlignment;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// ITextShaper 的 Avalonia 实现。它负责整形和断行；
/// Core 只拿回一个 ITextLayout，不接触字形。
/// </summary>
public sealed class AvaloniaTextShaper : ITextShaper
{
    public ITextLayout Create(string text, TextStyle style, double maxWidth)
    {
        var typeface = new Typeface(
            new FontFamily(style.FontFamily),
            Map(style.Style),
            (AvaloniaFontWeight)(int)style.Weight);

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

    internal static global::Avalonia.Media.Color ToAvalonia(CoreColor color) =>
        new(color.A, color.R, color.G, color.B);
}

/// <summary>已经整形好的文本。后端绘制时才把它变成 FormattedText.Draw。</summary>
public sealed class AvaloniaTextLayout : ITextLayout
{
    internal AvaloniaTextLayout(FormattedText formattedText, CoreColor color)
    {
        FormattedText = formattedText;
        Color = color;
    }

    internal FormattedText FormattedText { get; }

    /// <summary>整形时写进 FormattedText 的前景色。绘制时若传入颜色不同才覆盖。</summary>
    internal CoreColor Color { get; }

    public Size Size => new(FormattedText.Width, FormattedText.Height);

    public double Baseline => FormattedText.Baseline;

    public void Draw(ITextDrawingContext context, Point origin, CoreColor color) =>
        context.DrawTextLayout(this, origin, color);
}
