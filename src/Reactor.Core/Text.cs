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
    double LetterSpacing = 0,
    double BaselineShift = 0,
    Brush? Brush = null)
{
    public static TextStyle Default => new("Segoe UI", 14, Color: Color.Hex(0xFFFFFFFF));

    public TextStyle WithColor(Color color) => this with { Color = color };

    /// <summary>实际生效的画刷：显式 <see cref="Brush"/> 优先，否则由 <see cref="Color"/> 转的纯色。</summary>
    public Brush EffectiveBrush => Brush ?? global::Reactor.Core.Brush.Solid(Color);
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

    /// <summary>
    /// 以画刷绘制（渐变文本）。默认实现只支持纯色画刷（回退到颜色路径）；
    /// 渐变画刷需要后端覆盖本方法或在绘制上下文里覆盖其 Brush 重载，否则明确抛错。
    /// </summary>
    void Draw(ITextDrawingContext context, Point origin, Brush brush)
    {
        if (brush is SolidColor solid)
            Draw(context, origin, solid.Color);
        else
            throw new NotSupportedException(
                $"文本后端 {GetType().Name} 不支持渐变画刷绘制；请覆盖 Draw(ITextDrawingContext, Point, Brush)。");
    }
}

/// <summary>
/// 已整形文本的查询能力。对应 Compose 的 <c>TextLayoutResult</c> 查询子集：
/// offset ↔ 坐标、行索引、行度量、光标矩形和字符包围盒。
///
/// <see cref="ITextLayout"/> 只保证“能画”；后端如果还能回答这些查询，就实现本接口。
/// <see cref="TextLayoutResult"/> 只在后端实现本接口时暴露查询，否则抛
/// <see cref="NotSupportedException"/>，不返回假坐标。
///
/// 所有坐标的原点都是文本布局左上角，和 Compose 的 <c>TextLayoutResult</c> 一致；
/// 行索引从 0 开始，offset 是 UTF-16 代码单元下标，和 <see cref="AnnotatedString"/> 一致。
/// </summary>
public interface ITextLayoutQuery
{
    /// <summary>行数。空文本也按 1 行处理，和 Compose 一致。</summary>
    int LineCount { get; }

    /// <summary>行首 offset（包含）。</summary>
    int GetLineStart(int lineIndex);

    /// <summary>
    /// 行尾 offset（不包含）。默认包含行尾换行符；
    /// <paramref name="visibleEnd"/> 为 true 时去掉行尾换行和尾随空白。
    /// </summary>
    int GetLineEnd(int lineIndex, bool visibleEnd = false);

    /// <summary>行顶 y 坐标。</summary>
    double GetLineTop(int lineIndex);

    /// <summary>行底 y 坐标。</summary>
    double GetLineBottom(int lineIndex);

    /// <summary>行基线 y 坐标（从布局顶部算起）。</summary>
    double GetLineBaseline(int lineIndex);

    /// <summary>行左边界 x 坐标（包含对齐偏移）。</summary>
    double GetLineLeft(int lineIndex);

    /// <summary>行右边界 x 坐标（包含对齐偏移）。</summary>
    double GetLineRight(int lineIndex);

    /// <summary>
    /// offset 所在行。offset &lt; 0 返回 0；offset 超过文本长度返回最后一行。
    /// </summary>
    int GetLineForOffset(int offset);

    /// <summary>
    /// 最接近给定纵向坐标的行。纵向坐标在首行之上返回 0，在末行之下返回最后一行。
    /// </summary>
    int GetLineForVerticalPosition(double vertical);

    /// <summary>
    /// 在 offset 处插入字符时的水平位置（布局坐标）。
    /// <paramref name="usePrimaryDirection"/> 只在 BiDi 方向切换点有意义；
    /// 当前后端只支持 LTR，两个取值结果相同。
    /// </summary>
    double GetHorizontalPosition(int offset, bool usePrimaryDirection = true);

    /// <summary>
    /// 最接近给定布局坐标的字符 offset。纵向坐标超过最后一行时返回文本长度，
    /// 和 Compose 的 Android 实现一致。
    /// </summary>
    int GetOffsetForPosition(Point position);

    /// <summary>
    /// offset 处字符的包围盒。offset 等于文本长度时返回末尾光标矩形。
    /// </summary>
    Rect GetBoundingBox(int offset);

    /// <summary>
    /// offset 处光标的矩形。宽度为 0，左右边界都等于插入点 x 坐标，
    /// 调用方按需自行加光标宽度；上下边界是所在行的 top/bottom。
    /// </summary>
    Rect GetCursorRect(int offset);
}

/// <summary>
/// 文本范围查询能力。对应 Compose <c>TextLayoutResult</c> 里“范围 → 几何 / 几何 → 范围”
/// 的一组查询：单词边界、范围包围盒、范围路径、矩形覆盖范围。
///
/// 它和 <see cref="ITextLayoutQuery"/> 分开，是为了让只实现单点查询的后端保持兼容；
/// 只实现单点查询时，范围查询会明确抛 <see cref="NotSupportedException"/>。
/// </summary>
public interface ITextLayoutRangeQuery : ITextLayoutQuery
{
    /// <summary>
    /// 返回包含 <paramref name="offset"/> 的单词范围，规则与 Compose
    /// <c>getWordBoundary</c> 一致：空格、标点等非单词字符各自成段。
    /// </summary>
    TextRange GetWordBoundary(int offset);

    /// <summary>
    /// 返回覆盖 <paramref name="range"/> 的包围盒。多行和 BiDi 文本会拆成多个连续段，
    /// 顺序为先从上到下、同一行内再从左到右。
    /// <paramref name="clip"/> 为 true 时把盒裁剪到布局矩形内。
    /// </summary>
    IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true);

    /// <summary>
    /// 返回覆盖 <paramref name="range"/> 的矩形选区路径。默认由包围盒拼成；
    /// 后端可以覆盖为更精确的几何。
    /// </summary>
    IPath GetPathForRange(TextRange range) =>
        new RectPath(FillBoundingBoxes(range));

    /// <summary>
    /// 返回落在 <paramref name="rect"/> 内、按 <paramref name="granularity"/> 切分后的文本范围。
    /// 默认实现逐个候选段测试包围盒，和后端无关；没有命中时返回 <see cref="TextRange.Zero"/>。
    /// </summary>
    TextRange GetRangeForRect(
        Rect rect,
        TextGranularity granularity,
        TextInclusionStrategy inclusion) =>
        TextRangeGeometry.GetRangeForRect(this, rect, granularity, inclusion);
}

/// <summary>
/// 后端文本绘制入口。Avalonia 实现负责把 ITextLayout 翻译成 FormattedText.Draw。
/// </summary>
public interface ITextDrawingContext
{
    void DrawTextLayout(ITextLayout layout, Point origin, Color color);

    /// <summary>
    /// 以画刷绘制文本布局。默认实现只支持纯色画刷（回退到颜色重载）；
    /// 渐变画刷需要具体后端上下文覆盖本方法。
    /// </summary>
    void DrawTextLayout(ITextLayout layout, Point origin, Brush brush)
    {
        if (brush is SolidColor solid)
            DrawTextLayout(layout, origin, solid.Color);
        else
            throw new NotSupportedException(
                $"文本后端上下文 {GetType().Name} 不支持渐变画刷绘制；请覆盖 DrawTextLayout(ITextLayout, Point, Brush)。");
    }
}

/// <summary>
/// 文本整形/断行入口。测试用固定宽度 mock，生产用 Avalonia 的 FormattedText / TextLayout。
/// </summary>
public interface ITextShaper
{
    ITextLayout Create(string text, TextStyle style, double maxWidth);

    /// <summary>
    /// 带方向的整形重载。默认只支持 LTR；后端需要显式覆盖才能接到
    /// <see cref="LayoutDirection.Rtl"/>，避免静默返回“看起来是 LTR”的布局。
    /// </summary>
    ITextLayout Create(
        string text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection) =>
        layoutDirection == LayoutDirection.Ltr
            ? Create(text, style, maxWidth)
            : throw new NotSupportedException(
                $"文本后端 {GetType().Name} 还不支持 RTL/BiDi（默认只支持 LTR）；请覆盖四参数 Create。");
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

    ITextLayout Create(
        AnnotatedString text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection) =>
        layoutDirection == LayoutDirection.Ltr
            ? Create(text, style, maxWidth)
            : throw new NotSupportedException(
                $"文本后端 {GetType().Name} 还不支持 RTL/BiDi（默认只支持 LTR）；请覆盖四参数 Create。");
}
