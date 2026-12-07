using System;

namespace Reactor.Core;

public enum TextAlignment
{
    Left,
    Center,
    Right,
    Justify,
}

public enum TextWrapping
{
    NoWrap,
    Wrap,
    WrapWithOverflow,
}

public enum FontWeight
{
    Normal = 400,
    SemiBold = 600,
    Bold = 700,
}

public enum FontStyle
{
    Normal,
    Italic,
    Oblique,
}

/// <summary>
/// 文本样式。Core 只描述样式，不做整形、断行、字体回退。
/// </summary>
public readonly record struct TextStyle(
    string FontFamily,
    double FontSize,
    FontWeight Weight = FontWeight.Normal,
    FontStyle Style = FontStyle.Normal,
    Color Color = default,
    TextAlignment Alignment = TextAlignment.Left,
    TextWrapping Wrapping = TextWrapping.NoWrap,
    double LineHeight = 0,
    double LetterSpacing = 0)
{
    public static TextStyle Default => new("Segoe UI", 14, Color: Color.Hex(0xFFFFFFFF));

    public TextStyle WithColor(Color color) => this with { Color = color };
}

/// <summary>
/// 一段已经整形好的文本。Core 只持有它、测量它、把它放进 DrawList；
/// 真正的字形、断行、字体回退由 ITextShaper 的实现负责。
/// </summary>
public interface ITextLayout
{
    Size Size { get; }

    double Baseline { get; }

    /// <summary>
    /// 把自己画到后端。Core 不解释字形，只把后端上下文传进来。
    /// </summary>
    void Draw(ITextDrawingContext context, Point origin, Color color);
}

/// <summary>
/// 后端文本绘制入口。Avalonia 实现负责把 ITextLayout 翻译成 FormattedText.Draw。
/// </summary>
public interface ITextDrawingContext
{
    void DrawTextLayout(ITextLayout layout, Point origin, Color color);
}

/// <summary>
/// 文本整形/断行入口。测试用固定宽度 mock，生产用 Avalonia 的 FormattedText / TextLayout。
/// </summary>
public interface ITextShaper
{
    ITextLayout Create(string text, TextStyle style, double maxWidth);
}

/// <summary>
/// 支持逐段样式的文本整形入口。对应 Compose 里 <c>TextMeasurer</c> 调用的
/// <c>MultiParagraph</c> 构造路径。
///
/// 只有能真正把 span 映射到后端 run 的 shaper 才实现它；<see cref="TextMeasurer"/>
/// 遇到带 span 的文本而 shaper 没实现时会报错，而不是静默丢掉样式。
/// </summary>
public interface IAnnotatedTextShaper : ITextShaper
{
    ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth);
}
